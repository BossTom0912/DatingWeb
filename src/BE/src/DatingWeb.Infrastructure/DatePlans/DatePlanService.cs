using System.Data;
using System.Globalization;
using System.Text.Json;
using DatingWeb.Application.Common;
using DatingWeb.Application.DatePlans;
using DatingWeb.Application.Files;
using DatingWeb.Application.PiggyBank;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.DatePlans;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace DatingWeb.Infrastructure.DatePlans;

public sealed class DatePlanService : IDatePlanService
{
    private const int MaxPlanTitleLength = 200;
    private const int MaxPlanDescriptionLength = 2000;
    private const int MaxLocationNameLength = 250;
    private const decimal MaxBudgetAmount = 9999999999999999.99m;
    private const int MaxActivityTitleLength = 180;
    private const int MaxActivityDescriptionLength = 1000;
    private const int MaxChecklistTextLength = 300;
    private const int MaxDiaryContentLength = 3000;
    private const int MaxDiaryMoodLength = 30;
    private const int MaxDiaryNotesLimit = 200;

    private static readonly HashSet<string> AllowedSortFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "plannedAt",
        "createdAt",
        "updatedAt",
        "title",
        "status",
        "progressPercent"
    };

    private readonly DatingWebDbContext _dbContext;
    private readonly ICoupleAccessGuard _coupleAccessGuard;
    private readonly ITransactionLockHelper _transactionLockHelper;
    private readonly IFileStorageService _fileStorageService;
    private readonly IAuditWriter _auditWriter;
    private readonly IDbExceptionMapper _dbExceptionMapper;
    private readonly PagingOptions _pagingOptions;
    private readonly DatePlannerOptions _datePlannerOptions;
    private readonly PiggyBankOptions _piggyBankOptions;
    private readonly TimeProvider _timeProvider;
    private readonly IRealtimeCoupleNotifier? _realtimeNotifier;
    private readonly IAppSettingReader? _appSettingReader;
    private readonly ILogger<DatePlanService> _logger;

    public DatePlanService(
        DatingWebDbContext dbContext,
        ICoupleAccessGuard coupleAccessGuard,
        ITransactionLockHelper transactionLockHelper,
        IFileStorageService fileStorageService,
        IAuditWriter auditWriter,
        IDbExceptionMapper dbExceptionMapper,
        PagingOptions pagingOptions,
        IOptions<DatePlannerOptions> datePlannerOptions,
        TimeProvider timeProvider,
        IRealtimeCoupleNotifier? realtimeNotifier = null,
        IOptions<PiggyBankOptions>? piggyBankOptions = null,
        IAppSettingReader? appSettingReader = null,
        ILogger<DatePlanService>? logger = null)
    {
        _dbContext = dbContext;
        _coupleAccessGuard = coupleAccessGuard;
        _transactionLockHelper = transactionLockHelper;
        _fileStorageService = fileStorageService;
        _auditWriter = auditWriter;
        _dbExceptionMapper = dbExceptionMapper;
        _pagingOptions = pagingOptions;
        _datePlannerOptions = datePlannerOptions.Value;
        _piggyBankOptions = piggyBankOptions?.Value ?? new PiggyBankOptions();
        _timeProvider = timeProvider;
        _realtimeNotifier = realtimeNotifier;
        _appSettingReader = appSettingReader;
        _logger = logger ?? NullLogger<DatePlanService>.Instance;
    }

    public async Task<ApplicationResult<PagedResult<DatePlanSummaryResponse>>> ListAsync(
        Guid userId,
        DatePlanQuery query,
        CancellationToken cancellationToken = default)
    {
        var pagingError = _pagingOptions.Validate(query.PageNumber, query.PageSize);
        if (pagingError is not null)
        {
            return ApplicationResult<PagedResult<DatePlanSummaryResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                pagingError.Code,
                pagingError.Message);
        }

        if (query.CoupleId == Guid.Empty)
        {
            return ApplicationResult<PagedResult<DatePlanSummaryResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "coupleId cannot be an empty GUID.",
                "coupleId");
        }

        DatePlanStatus? statusFilter = null;
        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            if (!TryParseDatePlanStatus(query.Status, out var parsedStatus))
            {
                return ApplicationResult<PagedResult<DatePlanSummaryResponse>>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.ValidationInvalidFormat,
                    "status must be one of Draft, Planned, Done, Cancelled, Archived.",
                    "status");
            }
            statusFilter = parsedStatus;
        }

        if (query.FromDate.HasValue && query.ToDate.HasValue && query.FromDate.Value > query.ToDate.Value)
        {
            return ApplicationResult<PagedResult<DatePlanSummaryResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationOutOfRange,
                "fromDate cannot be later than toDate.",
                "fromDate");
        }

        var sortBy = string.IsNullOrWhiteSpace(query.SortBy) ? "plannedAt" : query.SortBy.Trim();
        if (!AllowedSortFields.Contains(sortBy))
        {
            return ApplicationResult<PagedResult<DatePlanSummaryResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "sortBy must be one of plannedAt, createdAt, updatedAt, title, status, progressPercent.",
                "sortBy");
        }

        var sortDirection = string.IsNullOrWhiteSpace(query.SortDirection) ? "desc" : query.SortDirection.Trim();
        if (!IsValidSortDirection(sortDirection))
        {
            return ApplicationResult<PagedResult<DatePlanSummaryResponse>>.Failure(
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
            return ApplicationResult<PagedResult<DatePlanSummaryResponse>>.Failure(
                accessResult.ErrorStatus ?? ApplicationResultStatus.NotFound,
                accessResult.ErrorCode ?? ErrorCodes.CoupleNotFound,
                accessResult.ErrorMessage ?? "Couple not found.");
        }

        var coupleId = accessResult.CoupleId.Value;
        var timeZone = _datePlannerOptions.ResolveTimeZone();

        IQueryable<DatePlan> plansQuery = _dbContext.DatePlans
            .AsNoTracking()
            .Where(p => p.CoupleId == coupleId && !p.IsDeleted);

        if (statusFilter.HasValue)
        {
            plansQuery = plansQuery.Where(p => p.Status == statusFilter.Value);
        }
        else if (!query.IncludeArchived)
        {
            plansQuery = plansQuery.Where(p => p.Status != DatePlanStatus.Archived);
        }

        if (query.FromDate.HasValue && TryConvertLocalDateStartToUtc(query.FromDate.Value, timeZone, out var fromUtc))
        {
            plansQuery = plansQuery.Where(p => p.PlannedAt >= fromUtc);
        }

        if (query.ToDate.HasValue && query.ToDate.Value < DateOnly.MaxValue)
        {
            var toExclusiveUtc = ConvertLocalDateStartToUtc(query.ToDate.Value.AddDays(1), timeZone);
            plansQuery = plansQuery.Where(p => p.PlannedAt < toExclusiveUtc);
        }

        var searchTerm = NormalizeOptional(query.Search ?? query.Keyword);
        if (searchTerm is not null)
        {
            plansQuery = plansQuery.Where(p =>
                p.Title.Contains(searchTerm)
                || (p.Description != null && p.Description.Contains(searchTerm))
                || (p.LocationName != null && p.LocationName.Contains(searchTerm))
                || _dbContext.DatePlanLocations.Any(l => l.DatePlanId == p.Id && l.Name.Contains(searchTerm)));
        }

        var totalItems = await plansQuery.CountAsync(cancellationToken);

        var ascending = string.Equals(sortDirection, "asc", StringComparison.OrdinalIgnoreCase);
        plansQuery = ApplySorting(plansQuery, sortBy, ascending);

        var pagedPlans = await plansQuery.ToPagedListAsync(query.PageNumber, query.PageSize, totalItems, cancellationToken);

        var planIds = pagedPlans.Select(p => p.Id).ToArray();
        var counts = await LoadPlanSummaryCountsAsync(planIds, userId, cancellationToken);

        var items = pagedPlans.Select(p => ToSummaryResponse(p, counts, timeZone)).ToArray();

        return ApplicationResult<PagedResult<DatePlanSummaryResponse>>.Success(
            PagedResult<DatePlanSummaryResponse>.Create(items, query.PageNumber, query.PageSize, totalItems));
    }

    public async Task<ApplicationResult<DatePlanDetailResponse>> GetByIdAsync(
        Guid userId,
        Guid datePlanId,
        CancellationToken cancellationToken = default)
    {
        var plan = await _dbContext.DatePlans
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == datePlanId && !p.IsDeleted, cancellationToken);

        if (plan is null)
        {
            return DatePlanNotFoundFailure<DatePlanDetailResponse>();
        }

        var accessResult = await _coupleAccessGuard.CheckAccessAsync(
            userId,
            plan.CoupleId,
            CoupleAccessType.Read,
            cancellationToken);

        if (!accessResult.IsSuccess)
        {
            return DatePlanNotFoundFailure<DatePlanDetailResponse>();
        }

        var detail = await BuildDetailResponseAsync(plan, userId, cancellationToken);
        return ApplicationResult<DatePlanDetailResponse>.Success(detail);
    }

    public async Task<ApplicationResult<DatePlanDetailResponse>> CreateAsync(
        Guid userId,
        CreateDatePlanRequest request,
        CancellationToken cancellationToken = default)
    {
        var validated = ValidatePlanInput(
            request.Title,
            request.Description,
            request.PlannedAt,
            request.LocationName,
            request.Locations,
            request.BudgetAmount,
            request.CurrencyCode,
            request.CoverFileId);

        if (!validated.IsSuccess || validated.Value is null)
        {
            return ApplicationResult<DatePlanDetailResponse>.Failure(
                validated.Status,
                validated.Error!.Code,
                validated.Error.Message,
                validated.Error.Field);
        }

        var initialStatus = DatePlanStatus.Draft;
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            if (!TryParseDatePlanStatus(request.Status, out initialStatus))
            {
                return ApplicationResult<DatePlanDetailResponse>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.ValidationInvalidFormat,
                    "Status must be Draft or Planned when creating a date plan.",
                    "status");
            }

            if (initialStatus is not (DatePlanStatus.Draft or DatePlanStatus.Planned))
            {
                return ApplicationResult<DatePlanDetailResponse>.Failure(
                    ApplicationResultStatus.Conflict,
                    ErrorCodes.DatePlanInvalidStatusTransition,
                    "Date plan can only be created in Draft or Planned status.",
                    "status");
            }
        }

        var activeLookup = await _dbContext.CoupleMembers
            .AsNoTracking()
            .Where(m => m.UserId == userId && m.Status == CoupleMemberStatus.Active)
            .Select(m => new { m.CoupleId })
            .FirstOrDefaultAsync(cancellationToken);

        if (activeLookup is null)
        {
            return ApplicationResult<DatePlanDetailResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.CoupleNotFound,
                "Active couple not found.");
        }

        var coupleId = activeLookup.CoupleId;
        var input = validated.Value;

        try
        {
            var createdLinkedGoal = false;
            var result = await _transactionLockHelper.ExecuteWithCoupleLockAsync(
                coupleId,
                async ct =>
                {
                    _dbContext.ChangeTracker.Clear();

                    var isActiveMember = await _dbContext.CoupleMembers
                        .AsNoTracking()
                        .AnyAsync(m => m.CoupleId == coupleId && m.UserId == userId && m.Status == CoupleMemberStatus.Active, ct);

                    if (!isActiveMember)
                    {
                        return ApplicationResult<DatePlanDetailResponse>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.CoupleDisconnectedReadonly,
                            "Couple is disconnected, cannot perform write mutations.");
                    }

                    var now = _timeProvider.GetUtcNow().UtcDateTime;
                    var plan = DatePlan.Create(
                        coupleId,
                        input.Title,
                        input.Description,
                        input.PlannedAtUtc,
                        input.LocationName,
                        input.BudgetAmount,
                        input.CurrencyCode,
                        input.CoverFileId,
                        initialStatus,
                        userId,
                        now);

                    if (input.CoverFileId.HasValue)
                    {
                        var bindFailure = await ValidateAndBindCoverFileAsync<DatePlanDetailResponse>(
                            input.CoverFileId.Value,
                            userId,
                            coupleId,
                            plan.Id,
                            ct);

                        if (bindFailure is not null)
                        {
                            return bindFailure;
                        }
                    }

                    _dbContext.DatePlans.Add(plan);
                    await ReplacePlanLocationsAsync(plan.Id, input.Locations, ct);

                    if (input.BudgetAmount.HasValue && input.CurrencyCode is not null)
                    {
                        var localDate = ConvertUtcToPlanLocalDate(input.PlannedAtUtc);
                        var linkedGoal = PiggyBankGoal.Create(
                            coupleId,
                            input.Title,
                            input.BudgetAmount.Value,
                            input.CurrencyCode,
                            localDate,
                            userId,
                            now,
                            plan.Id);

                        if (!_dbContext.Database.IsSqlServer())
                        {
                            linkedGoal.AdvanceRowVersionForNonSqlProvider();
                        }

                        _dbContext.PiggyBankGoals.Add(linkedGoal);
                        _auditWriter.Stage(
                            userId,
                            "PiggyBankGoal.Created",
                            "PiggyBankGoal",
                            linkedGoal.Id,
                            null,
                            SerializeLinkedGoalAuditSnapshot(linkedGoal),
                            eventId: Guid.NewGuid());
                        createdLinkedGoal = true;
                    }

                    _auditWriter.Stage(
                        userId,
                        "DatePlan.Created",
                        "DatePlan",
                        plan.Id,
                        null,
                        SerializePlanAuditSnapshot(plan, input.Locations),
                        eventId: Guid.NewGuid());

                    await _dbContext.SaveChangesAsync(ct);

                    var detail = await BuildDetailResponseAsync(plan, userId, ct);
                    return ApplicationResult<DatePlanDetailResponse>.Success(detail, ApplicationResultStatus.Created);
                },
                cancellationToken);

            if (result.IsSuccess && result.Value is not null)
            {
                await NotifyDatePlanRealtimeAsync(coupleId, result.Value.Id, "PlanCreated", notifyPiggyChanged: createdLinkedGoal);
            }

            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return MapExceptionFailure<DatePlanDetailResponse>(ex);
        }
    }

    public async Task<ApplicationResult<DatePlanDetailResponse>> UpdateAsync(
        Guid userId,
        Guid datePlanId,
        UpdateDatePlanRequest request,
        CancellationToken cancellationToken = default)
    {
        var validated = ValidatePlanInput(
            request.Title,
            request.Description,
            request.PlannedAt,
            request.LocationName,
            request.Locations,
            request.BudgetAmount,
            request.CurrencyCode,
            request.CoverFileId);

        if (!validated.IsSuccess || validated.Value is null)
        {
            return ApplicationResult<DatePlanDetailResponse>.Failure(
                validated.Status,
                validated.Error!.Code,
                validated.Error.Message,
                validated.Error.Field);
        }

        var input = validated.Value;
        var syncedPiggyGoal = false;

        return await ExecutePlanMutationAsync(
            userId,
            datePlanId,
            async (plan, now, ct) =>
            {
                var partnerCheck = await EnsurePartnerEditAllowedAsync<DatePlanDetailResponse>(plan, userId, ct);
                if (partnerCheck is not null)
                {
                    return partnerCheck;
                }

                if (plan.Status is not (DatePlanStatus.Draft or DatePlanStatus.Planned))
                {
                    return ApplicationResult<DatePlanDetailResponse>.Failure(
                        ApplicationResultStatus.Conflict,
                        ErrorCodes.DatePlanInvalidStatusTransition,
                        $"Date plan in {plan.Status} status cannot be modified.");
                }

                if (input.CoverFileId.HasValue && input.CoverFileId.Value != plan.CoverFileId)
                {
                    var bindFailure = await ValidateAndBindCoverFileAsync<DatePlanDetailResponse>(
                        input.CoverFileId.Value,
                        userId,
                        plan.CoupleId,
                        plan.Id,
                        ct);

                    if (bindFailure is not null)
                    {
                        return bindFailure;
                    }
                }

                // Canonical lock order: Couples (ExecutePlanMutationAsync) -> DatePlans -> PiggyBankGoals
                var linkedGoal = await AcquireLockedLinkedPiggyGoalAsync(plan.Id, ct);
                var linkedTxCount = linkedGoal is null
                    ? 0
                    : await _dbContext.PiggyBankTransactions.AsNoTracking().CountAsync(t => t.GoalId == linkedGoal.Id, ct);

                var allowExistingOverTarget = linkedGoal is not null
                    && input.BudgetAmount.HasValue
                    && input.BudgetAmount.Value == linkedGoal.TargetAmount
                    && await GetAllowOverTargetContributionAsync(ct);

                if (linkedGoal is not null && input.BudgetAmount.HasValue && input.CurrencyCode is not null)
                {
                    if (linkedTxCount > 0 && !string.Equals(input.CurrencyCode, linkedGoal.CurrencyCode, StringComparison.Ordinal))
                    {
                        return ApplicationResult<DatePlanDetailResponse>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.PiggyGoalCurrencyLocked,
                            "Currency code cannot be changed because the linked Piggy Bank goal already has recorded transactions.",
                            "currencyCode");
                    }

                    if (input.BudgetAmount.Value < linkedGoal.CurrentAmount && !allowExistingOverTarget)
                    {
                        return ApplicationResult<DatePlanDetailResponse>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.DatePlanBudgetBelowPiggyCurrentAmount,
                            "Date plan budget cannot be lower than the linked Piggy Bank goal's current saved amount.",
                            "budgetAmount");
                    }
                }
                else if (linkedGoal is not null && !input.BudgetAmount.HasValue)
                {
                    if (linkedTxCount > 0 || linkedGoal.CurrentAmount > 0m)
                    {
                        return ApplicationResult<DatePlanDetailResponse>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.PiggyGoalHasTransactions,
                            "Cannot clear budget while the linked Piggy Bank goal has recorded transactions or balance.",
                            "budgetAmount");
                    }
                }

                var previousLocations = await ReplacePlanLocationsAsync(plan.Id, input.Locations, ct);
                var oldSnapshot = SerializePlanAuditSnapshot(plan, previousLocations);

                plan.Update(
                    input.Title,
                    input.Description,
                    input.PlannedAtUtc,
                    input.LocationName,
                    input.BudgetAmount,
                    input.CurrencyCode,
                    input.CoverFileId,
                    userId,
                    now);

                var localDate = ConvertUtcToPlanLocalDate(input.PlannedAtUtc);
                if (linkedGoal is null && input.BudgetAmount.HasValue && input.CurrencyCode is not null)
                {
                    var newLinkedGoal = PiggyBankGoal.Create(
                        plan.CoupleId,
                        input.Title,
                        input.BudgetAmount.Value,
                        input.CurrencyCode,
                        localDate,
                        userId,
                        now,
                        plan.Id);

                    if (!_dbContext.Database.IsSqlServer())
                    {
                        newLinkedGoal.AdvanceRowVersionForNonSqlProvider();
                    }

                    _dbContext.PiggyBankGoals.Add(newLinkedGoal);
                    _auditWriter.Stage(
                        userId,
                        "PiggyBankGoal.Created",
                        "PiggyBankGoal",
                        newLinkedGoal.Id,
                        null,
                        SerializeLinkedGoalAuditSnapshot(newLinkedGoal),
                        eventId: Guid.NewGuid());
                    syncedPiggyGoal = true;
                }
                else if (linkedGoal is not null && input.BudgetAmount.HasValue && input.CurrencyCode is not null)
                {
                    var oldGoalSnapshot = SerializeLinkedGoalAuditSnapshot(linkedGoal);
                    linkedGoal.UpdateDetails(
                        input.Title,
                        input.BudgetAmount.Value,
                        input.CurrencyCode,
                        localDate,
                        hasTransactions: linkedTxCount > 0,
                        now,
                        allowReopenCompletedGoal: true,
                        allowTargetBelowCurrentAmount: allowExistingOverTarget);

                    if (!_dbContext.Database.IsSqlServer())
                    {
                        linkedGoal.AdvanceRowVersionForNonSqlProvider();
                    }

                    _dbContext.Entry(linkedGoal).Property(g => g.UpdatedAt).IsModified = true;
                    _auditWriter.Stage(
                        userId,
                        "PiggyBankGoal.Updated",
                        "PiggyBankGoal",
                        linkedGoal.Id,
                        oldGoalSnapshot,
                        SerializeLinkedGoalAuditSnapshot(linkedGoal),
                        eventId: Guid.NewGuid());
                    syncedPiggyGoal = true;
                }
                else if (linkedGoal is not null && !input.BudgetAmount.HasValue)
                {
                    var oldGoalSnapshot = SerializeLinkedGoalAuditSnapshot(linkedGoal);
                    linkedGoal.Archive(now);
                    if (!_dbContext.Database.IsSqlServer())
                    {
                        linkedGoal.AdvanceRowVersionForNonSqlProvider();
                    }

                    _dbContext.Entry(linkedGoal).Property(g => g.UpdatedAt).IsModified = true;
                    _auditWriter.Stage(
                        userId,
                        "PiggyBankGoal.Archived",
                        "PiggyBankGoal",
                        linkedGoal.Id,
                        oldGoalSnapshot,
                        SerializeLinkedGoalAuditSnapshot(linkedGoal),
                        eventId: Guid.NewGuid());
                    syncedPiggyGoal = true;
                }

                _auditWriter.Stage(
                    userId,
                    "DatePlan.Updated",
                    "DatePlan",
                    plan.Id,
                    oldSnapshot,
                    SerializePlanAuditSnapshot(plan, input.Locations),
                    eventId: Guid.NewGuid());

                await _dbContext.SaveChangesAsync(ct);

                var detail = await BuildDetailResponseAsync(plan, userId, ct);
                return ApplicationResult<DatePlanDetailResponse>.Success(detail);
            },
            cancellationToken,
            () => syncedPiggyGoal);
    }

    public async Task<ApplicationResult<DatePlanDetailResponse>> TransitionStatusAsync(
        Guid userId,
        Guid datePlanId,
        TransitionDatePlanStatusRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Status))
        {
            return ApplicationResult<DatePlanDetailResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "Status is required.",
                "status");
        }

        if (!TryParseDatePlanStatus(request.Status, out var targetStatus))
        {
            return ApplicationResult<DatePlanDetailResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "status must be one of Draft, Planned, Done, Cancelled, Archived.",
                "status");
        }

        var hasLinkedGoal = false;

        return await ExecutePlanMutationAsync(
            userId,
            datePlanId,
            async (plan, now, ct) =>
            {
                var partnerCheck = await EnsurePartnerEditAllowedAsync<DatePlanDetailResponse>(plan, userId, ct);
                if (partnerCheck is not null)
                {
                    return partnerCheck;
                }

                if (!DatePlan.CanTransitionTo(plan.Status, targetStatus))
                {
                    return ApplicationResult<DatePlanDetailResponse>.Failure(
                        ApplicationResultStatus.Conflict,
                        ErrorCodes.DatePlanInvalidStatusTransition,
                        $"Cannot transition date plan status from {plan.Status} to {targetStatus}.");
                }

                var previousStatus = plan.Status;
                plan.TransitionStatus(targetStatus, userId, now);

                _auditWriter.Stage(
                    userId,
                    "DatePlan.StatusChanged",
                    "DatePlan",
                    plan.Id,
                    JsonSerializer.Serialize(new { Status = previousStatus.ToString() }),
                    JsonSerializer.Serialize(new { Status = targetStatus.ToString() }),
                    eventId: Guid.NewGuid());

                await _dbContext.SaveChangesAsync(ct);

                var detail = await BuildDetailResponseAsync(plan, userId, ct);
                hasLinkedGoal = detail.LinkedPiggyGoal is not null;
                return ApplicationResult<DatePlanDetailResponse>.Success(detail);
            },
            cancellationToken,
            () => hasLinkedGoal);
    }

    public async Task<ApplicationResult<DatePlanActivityResponse>> AddActivityAsync(
        Guid userId,
        Guid datePlanId,
        CreateDatePlanActivityRequest request,
        CancellationToken cancellationToken = default)
    {
        var validated = ValidateActivityInput(
            request.Title,
            request.StartTime,
            request.EndTime,
            request.Description,
            request.LocationName,
            request.SortOrder,
            request.StartAt,
            request.EndAt);

        if (!validated.IsSuccess || validated.Value is null)
        {
            return ApplicationResult<DatePlanActivityResponse>.Failure(
                validated.Status,
                validated.Error!.Code,
                validated.Error.Message,
                validated.Error.Field);
        }

        var input = validated.Value;

        return await ExecutePlanMutationAsync(
            userId,
            datePlanId,
            async (plan, now, ct) =>
            {
                var partnerCheck = await EnsurePartnerEditAllowedAsync<DatePlanActivityResponse>(plan, userId, ct);
                if (partnerCheck is not null)
                {
                    return partnerCheck;
                }

                if (plan.Status is not (DatePlanStatus.Draft or DatePlanStatus.Planned))
                {
                    return ApplicationResult<DatePlanActivityResponse>.Failure(
                        ApplicationResultStatus.Conflict,
                        ErrorCodes.DatePlanInvalidStatusTransition,
                        $"Cannot add activities when date plan is in {plan.Status} status.");
                }

                var activity = DatePlanActivity.Create(
                    plan.Id,
                    input.StartTime,
                    input.EndTime,
                    input.Title,
                    input.Description,
                    input.LocationName,
                    input.SortOrder ?? 0);

                _dbContext.DatePlanActivities.Add(activity);

                _auditWriter.Stage(
                    userId,
                    "DatePlanActivity.Created",
                    "DatePlanActivity",
                    activity.Id,
                    null,
                    SerializeActivityAuditSnapshot(activity),
                    eventId: Guid.NewGuid());

                await _dbContext.SaveChangesAsync(ct);

                return ApplicationResult<DatePlanActivityResponse>.Success(
                    ToActivityResponse(activity),
                    ApplicationResultStatus.Created);
            },
            cancellationToken);
    }

    public async Task<ApplicationResult<DatePlanActivityResponse>> UpdateActivityAsync(
        Guid userId,
        Guid datePlanId,
        Guid activityId,
        UpdateDatePlanActivityRequest request,
        CancellationToken cancellationToken = default)
    {
        var validated = ValidateActivityInput(
            request.Title,
            request.StartTime,
            request.EndTime,
            request.Description,
            request.LocationName,
            request.SortOrder,
            request.StartAt,
            request.EndAt);

        if (!validated.IsSuccess || validated.Value is null)
        {
            return ApplicationResult<DatePlanActivityResponse>.Failure(
                validated.Status,
                validated.Error!.Code,
                validated.Error.Message,
                validated.Error.Field);
        }

        var input = validated.Value;

        return await ExecutePlanMutationAsync(
            userId,
            datePlanId,
            async (plan, now, ct) =>
            {
                var activity = await _dbContext.DatePlanActivities
                    .FirstOrDefaultAsync(a => a.Id == activityId && a.DatePlanId == plan.Id, ct);

                if (activity is null)
                {
                    return ApplicationResult<DatePlanActivityResponse>.Failure(
                        ApplicationResultStatus.NotFound,
                        ErrorCodes.DatePlanActivityNotFound,
                        "Date plan activity was not found.");
                }

                var partnerCheck = await EnsurePartnerEditAllowedAsync<DatePlanActivityResponse>(plan, userId, ct);
                if (partnerCheck is not null)
                {
                    return partnerCheck;
                }

                if (plan.Status is not (DatePlanStatus.Draft or DatePlanStatus.Planned))
                {
                    return ApplicationResult<DatePlanActivityResponse>.Failure(
                        ApplicationResultStatus.Conflict,
                        ErrorCodes.DatePlanInvalidStatusTransition,
                        $"Cannot update activities when date plan is in {plan.Status} status.");
                }

                var oldSnapshot = SerializeActivityAuditSnapshot(activity);
                activity.Update(
                    input.StartTime,
                    input.EndTime,
                    input.Title,
                    input.Description,
                    input.LocationName,
                    input.SortOrder ?? activity.SortOrder);

                _auditWriter.Stage(
                    userId,
                    "DatePlanActivity.Updated",
                    "DatePlanActivity",
                    activity.Id,
                    oldSnapshot,
                    SerializeActivityAuditSnapshot(activity),
                    eventId: Guid.NewGuid());

                await _dbContext.SaveChangesAsync(ct);

                return ApplicationResult<DatePlanActivityResponse>.Success(ToActivityResponse(activity));
            },
            cancellationToken);
    }

    public async Task<ApplicationResult<bool>> DeleteActivityAsync(
        Guid userId,
        Guid datePlanId,
        Guid activityId,
        CancellationToken cancellationToken = default)
    {
        return await ExecutePlanMutationAsync(
            userId,
            datePlanId,
            async (plan, now, ct) =>
            {
                var activity = await _dbContext.DatePlanActivities
                    .FirstOrDefaultAsync(a => a.Id == activityId && a.DatePlanId == plan.Id, ct);

                if (activity is null)
                {
                    return ApplicationResult<bool>.Failure(
                        ApplicationResultStatus.NotFound,
                        ErrorCodes.DatePlanActivityNotFound,
                        "Date plan activity was not found.");
                }

                var partnerCheck = await EnsurePartnerEditAllowedAsync<bool>(plan, userId, ct);
                if (partnerCheck is not null)
                {
                    return partnerCheck;
                }

                if (plan.Status is not (DatePlanStatus.Draft or DatePlanStatus.Planned))
                {
                    return ApplicationResult<bool>.Failure(
                        ApplicationResultStatus.Conflict,
                        ErrorCodes.DatePlanInvalidStatusTransition,
                        $"Cannot delete activities when date plan is in {plan.Status} status.");
                }

                var oldSnapshot = SerializeActivityAuditSnapshot(activity);
                _dbContext.DatePlanActivities.Remove(activity);

                _auditWriter.Stage(
                    userId,
                    "DatePlanActivity.Deleted",
                    "DatePlanActivity",
                    activity.Id,
                    oldSnapshot,
                    null,
                    eventId: Guid.NewGuid());

                await _dbContext.SaveChangesAsync(ct);

                return ApplicationResult<bool>.Success(true, ApplicationResultStatus.NoContent);
            },
            cancellationToken);
    }

    public async Task<ApplicationResult<DatePlanChecklistItemResponse>> AddChecklistItemAsync(
        Guid userId,
        Guid datePlanId,
        CreateDatePlanChecklistItemRequest request,
        CancellationToken cancellationToken = default)
    {
        var validated = ValidateChecklistInput(request.Title, request.Text, request.SortOrder);
        if (!validated.IsSuccess || validated.Value is null)
        {
            return ApplicationResult<DatePlanChecklistItemResponse>.Failure(
                validated.Status,
                validated.Error!.Code,
                validated.Error.Message,
                validated.Error.Field);
        }

        var input = validated.Value;

        return await ExecutePlanMutationAsync(
            userId,
            datePlanId,
            async (plan, now, ct) =>
            {
                var partnerCheck = await EnsurePartnerEditAllowedAsync<DatePlanChecklistItemResponse>(plan, userId, ct);
                if (partnerCheck is not null)
                {
                    return partnerCheck;
                }

                if (plan.Status is not (DatePlanStatus.Draft or DatePlanStatus.Planned))
                {
                    return ChecklistMutationBlockedFailure<DatePlanChecklistItemResponse>();
                }

                var items = await _dbContext.DatePlanChecklistItems
                    .Where(i => i.DatePlanId == plan.Id)
                    .ToListAsync(ct);

                var item = DatePlanChecklistItem.Create(plan.Id, input.Text, input.SortOrder ?? 0);
                _dbContext.DatePlanChecklistItems.Add(item);
                items.Add(item);

                var progress = CalculateProgressPercent(items);
                plan.UpdateProgress(progress, userId, now);

                _auditWriter.Stage(
                    userId,
                    "DatePlanChecklistItem.Created",
                    "DatePlanChecklistItem",
                    item.Id,
                    null,
                    JsonSerializer.Serialize(new { item.DatePlanId, item.Text, item.SortOrder, ProgressPercent = progress }),
                    eventId: Guid.NewGuid());

                await _dbContext.SaveChangesAsync(ct);

                return ApplicationResult<DatePlanChecklistItemResponse>.Success(
                    ToChecklistItemResponse(item, progress),
                    ApplicationResultStatus.Created);
            },
            cancellationToken);
    }

    public async Task<ApplicationResult<DatePlanChecklistItemResponse>> UpdateChecklistItemAsync(
        Guid userId,
        Guid datePlanId,
        Guid itemId,
        UpdateDatePlanChecklistItemRequest request,
        CancellationToken cancellationToken = default)
    {
        var validated = ValidateChecklistInput(request.Title, request.Text, request.SortOrder);
        if (!validated.IsSuccess || validated.Value is null)
        {
            return ApplicationResult<DatePlanChecklistItemResponse>.Failure(
                validated.Status,
                validated.Error!.Code,
                validated.Error.Message,
                validated.Error.Field);
        }

        var input = validated.Value;

        return await ExecutePlanMutationAsync(
            userId,
            datePlanId,
            async (plan, now, ct) =>
            {
                var items = await _dbContext.DatePlanChecklistItems
                    .Where(i => i.DatePlanId == plan.Id)
                    .ToListAsync(ct);

                var item = items.FirstOrDefault(i => i.Id == itemId);
                if (item is null)
                {
                    return ApplicationResult<DatePlanChecklistItemResponse>.Failure(
                        ApplicationResultStatus.NotFound,
                        ErrorCodes.DatePlanChecklistItemNotFound,
                        "Checklist item was not found.");
                }

                var partnerCheck = await EnsurePartnerEditAllowedAsync<DatePlanChecklistItemResponse>(plan, userId, ct);
                if (partnerCheck is not null)
                {
                    return partnerCheck;
                }

                if (plan.Status is not (DatePlanStatus.Draft or DatePlanStatus.Planned))
                {
                    return ChecklistMutationBlockedFailure<DatePlanChecklistItemResponse>();
                }

                var oldText = item.Text;
                var oldSortOrder = item.SortOrder;
                item.UpdateText(input.Text, input.SortOrder ?? item.SortOrder);

                var progress = CalculateProgressPercent(items);
                plan.UpdateProgress(progress, userId, now);

                _auditWriter.Stage(
                    userId,
                    "DatePlanChecklistItem.Updated",
                    "DatePlanChecklistItem",
                    item.Id,
                    JsonSerializer.Serialize(new { Text = oldText, SortOrder = oldSortOrder }),
                    JsonSerializer.Serialize(new { item.Text, item.SortOrder, ProgressPercent = progress }),
                    eventId: Guid.NewGuid());

                await _dbContext.SaveChangesAsync(ct);

                return ApplicationResult<DatePlanChecklistItemResponse>.Success(ToChecklistItemResponse(item, progress));
            },
            cancellationToken);
    }

    public async Task<ApplicationResult<bool>> DeleteChecklistItemAsync(
        Guid userId,
        Guid datePlanId,
        Guid itemId,
        CancellationToken cancellationToken = default)
    {
        return await ExecutePlanMutationAsync(
            userId,
            datePlanId,
            async (plan, now, ct) =>
            {
                var items = await _dbContext.DatePlanChecklistItems
                    .Where(i => i.DatePlanId == plan.Id)
                    .ToListAsync(ct);

                var item = items.FirstOrDefault(i => i.Id == itemId);
                if (item is null)
                {
                    return ApplicationResult<bool>.Failure(
                        ApplicationResultStatus.NotFound,
                        ErrorCodes.DatePlanChecklistItemNotFound,
                        "Checklist item was not found.");
                }

                var partnerCheck = await EnsurePartnerEditAllowedAsync<bool>(plan, userId, ct);
                if (partnerCheck is not null)
                {
                    return partnerCheck;
                }

                if (plan.Status is not (DatePlanStatus.Draft or DatePlanStatus.Planned))
                {
                    return ChecklistMutationBlockedFailure<bool>();
                }

                _dbContext.DatePlanChecklistItems.Remove(item);
                items.Remove(item);

                var progress = CalculateProgressPercent(items);
                plan.UpdateProgress(progress, userId, now);

                _auditWriter.Stage(
                    userId,
                    "DatePlanChecklistItem.Deleted",
                    "DatePlanChecklistItem",
                    item.Id,
                    JsonSerializer.Serialize(new { item.DatePlanId, item.Text, item.IsCompleted }),
                    JsonSerializer.Serialize(new { ProgressPercent = progress }),
                    eventId: Guid.NewGuid());

                await _dbContext.SaveChangesAsync(ct);

                return ApplicationResult<bool>.Success(true, ApplicationResultStatus.NoContent);
            },
            cancellationToken);
    }

    public async Task<ApplicationResult<DatePlanChecklistItemResponse>> CompleteChecklistItemAsync(
        Guid userId,
        Guid datePlanId,
        Guid itemId,
        CompleteDatePlanChecklistItemRequest? request,
        CancellationToken cancellationToken = default)
    {
        return await ExecutePlanMutationAsync(
            userId,
            datePlanId,
            async (plan, now, ct) =>
            {
                var items = await _dbContext.DatePlanChecklistItems
                    .Where(i => i.DatePlanId == plan.Id)
                    .ToListAsync(ct);

                var item = items.FirstOrDefault(i => i.Id == itemId);
                if (item is null)
                {
                    return ApplicationResult<DatePlanChecklistItemResponse>.Failure(
                        ApplicationResultStatus.NotFound,
                        ErrorCodes.DatePlanChecklistItemNotFound,
                        "Checklist item was not found.");
                }

                var partnerCheck = await EnsurePartnerEditAllowedAsync<DatePlanChecklistItemResponse>(plan, userId, ct);
                if (partnerCheck is not null)
                {
                    return partnerCheck;
                }

                if (plan.Status is not (DatePlanStatus.Draft or DatePlanStatus.Planned))
                {
                    return ChecklistMutationBlockedFailure<DatePlanChecklistItemResponse>();
                }

                var oldCompleted = item.IsCompleted;
                var nextCompleted = request?.IsCompleted ?? !oldCompleted;
                item.SetCompleted(nextCompleted, now);

                var progress = CalculateProgressPercent(items);
                plan.UpdateProgress(progress, userId, now);

                _auditWriter.Stage(
                    userId,
                    "DatePlanChecklistItem.CompletionToggled",
                    "DatePlanChecklistItem",
                    item.Id,
                    JsonSerializer.Serialize(new { IsCompleted = oldCompleted }),
                    JsonSerializer.Serialize(new { IsCompleted = nextCompleted, ProgressPercent = progress }),
                    eventId: Guid.NewGuid());

                await _dbContext.SaveChangesAsync(ct);

                return ApplicationResult<DatePlanChecklistItemResponse>.Success(ToChecklistItemResponse(item, progress));
            },
            cancellationToken);
    }

    public async Task<ApplicationResult<IReadOnlyList<DatePlanDiaryNoteResponse>>> ListDiaryNotesAsync(
        Guid userId,
        Guid datePlanId,
        CancellationToken cancellationToken = default)
    {
        var plan = await _dbContext.DatePlans
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == datePlanId && !p.IsDeleted, cancellationToken);

        if (plan is null)
        {
            return DatePlanNotFoundFailure<IReadOnlyList<DatePlanDiaryNoteResponse>>();
        }

        var accessResult = await _coupleAccessGuard.CheckAccessAsync(
            userId,
            plan.CoupleId,
            CoupleAccessType.Read,
            cancellationToken);

        if (!accessResult.IsSuccess)
        {
            return DatePlanNotFoundFailure<IReadOnlyList<DatePlanDiaryNoteResponse>>();
        }

        var notes = await _dbContext.DatePlanDiaryNotes
            .AsNoTracking()
            .Where(n => n.DatePlanId == plan.Id
                        && !n.IsDeleted
                        && n.Status == DiaryNoteStatus.Active
                        && (n.Visibility == DiaryVisibility.CoupleOnly
                            || (n.Visibility == DiaryVisibility.Private && n.UserId == userId)))
            .OrderBy(n => n.WrittenAt)
            .ThenBy(n => n.Id)
            .Take(MaxDiaryNotesLimit)
            .ToListAsync(cancellationToken);

        return ApplicationResult<IReadOnlyList<DatePlanDiaryNoteResponse>>.Success(
            notes.Select(ToDiaryNoteResponse).ToArray());
    }

    public async Task<ApplicationResult<DatePlanDiaryNoteResponse>> GetDiaryNoteByIdAsync(
        Guid userId,
        Guid datePlanId,
        Guid noteId,
        CancellationToken cancellationToken = default)
    {
        var plan = await _dbContext.DatePlans
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == datePlanId && !p.IsDeleted, cancellationToken);

        if (plan is null)
        {
            return DatePlanNotFoundFailure<DatePlanDiaryNoteResponse>();
        }

        var accessResult = await _coupleAccessGuard.CheckAccessAsync(
            userId,
            plan.CoupleId,
            CoupleAccessType.Read,
            cancellationToken);

        if (!accessResult.IsSuccess)
        {
            return DatePlanNotFoundFailure<DatePlanDiaryNoteResponse>();
        }

        var note = await _dbContext.DatePlanDiaryNotes
            .AsNoTracking()
            .FirstOrDefaultAsync(
                n => n.Id == noteId && n.DatePlanId == plan.Id && !n.IsDeleted && n.Status == DiaryNoteStatus.Active,
                cancellationToken);

        if (note is null || (note.Visibility == DiaryVisibility.Private && note.UserId != userId))
        {
            return DiaryNoteNotFoundFailure<DatePlanDiaryNoteResponse>();
        }

        return ApplicationResult<DatePlanDiaryNoteResponse>.Success(ToDiaryNoteResponse(note));
    }

    public async Task<ApplicationResult<DatePlanDiaryNoteResponse>> CreateDiaryNoteAsync(
        Guid userId,
        Guid datePlanId,
        CreateDatePlanDiaryNoteRequest request,
        CancellationToken cancellationToken = default)
    {
        var validated = ValidateDiaryNoteInput(
            request.Content,
            request.Mood,
            request.Visibility,
            defaultVisibility: DiaryVisibility.CoupleOnly);

        if (!validated.IsSuccess || validated.Value is null)
        {
            return ApplicationResult<DatePlanDiaryNoteResponse>.Failure(
                validated.Status,
                validated.Error!.Code,
                validated.Error.Message,
                validated.Error.Field);
        }

        var input = validated.Value;

        return await ExecutePlanMutationAsync(
            userId,
            datePlanId,
            async (plan, now, ct) =>
            {
                if (plan.Status == DatePlanStatus.Archived)
                {
                    return ApplicationResult<DatePlanDiaryNoteResponse>.Failure(
                        ApplicationResultStatus.Conflict,
                        ErrorCodes.DatePlanDiaryNoteReadonly,
                        "Cannot add diary notes to an archived date plan.");
                }

                if (plan.Status != DatePlanStatus.Done)
                {
                    return ApplicationResult<DatePlanDiaryNoteResponse>.Failure(
                        ApplicationResultStatus.Conflict,
                        ErrorCodes.DatePlanInvalidStatusTransition,
                        "Diary notes can only be added when the date plan is Done.");
                }

                var visibility = input.Visibility ?? DiaryVisibility.CoupleOnly;
                var note = DatePlanDiaryNote.Create(
                    plan.Id,
                    userId,
                    input.Content,
                    input.Mood,
                    visibility,
                    now);

                _dbContext.DatePlanDiaryNotes.Add(note);

                _auditWriter.Stage(
                    userId,
                    "DatePlanDiaryNote.Created",
                    "DatePlanDiaryNote",
                    note.Id,
                    null,
                    SerializeDiaryAuditSnapshot(note, includeText: visibility != DiaryVisibility.Private),
                    eventId: Guid.NewGuid());

                await _dbContext.SaveChangesAsync(ct);

                return ApplicationResult<DatePlanDiaryNoteResponse>.Success(
                    ToDiaryNoteResponse(note),
                    ApplicationResultStatus.Created);
            },
            cancellationToken);
    }

    public async Task<ApplicationResult<DatePlanDiaryNoteResponse>> UpdateDiaryNoteAsync(
        Guid userId,
        Guid datePlanId,
        Guid noteId,
        UpdateDatePlanDiaryNoteRequest request,
        CancellationToken cancellationToken = default)
    {
        var validated = ValidateDiaryNoteInput(
            request.Content,
            request.Mood,
            request.Visibility,
            defaultVisibility: null);

        if (!validated.IsSuccess || validated.Value is null)
        {
            return ApplicationResult<DatePlanDiaryNoteResponse>.Failure(
                validated.Status,
                validated.Error!.Code,
                validated.Error.Message,
                validated.Error.Field);
        }

        var input = validated.Value;

        return await ExecuteDiaryMutationAsync(
            userId,
            datePlanId,
            noteId,
            async (plan, note, now, ct) =>
            {
                var oldVisibility = note.Visibility;
                var newVisibility = input.Visibility ?? oldVisibility;
                var includeTextInAudit = oldVisibility != DiaryVisibility.Private
                    && newVisibility != DiaryVisibility.Private;

                var oldSnapshot = SerializeDiaryAuditSnapshot(note, includeTextInAudit);
                note.Update(input.Content, input.Mood, newVisibility, now);

                _auditWriter.Stage(
                    userId,
                    "DatePlanDiaryNote.Updated",
                    "DatePlanDiaryNote",
                    note.Id,
                    oldSnapshot,
                    SerializeDiaryAuditSnapshot(note, includeTextInAudit),
                    eventId: Guid.NewGuid());

                await _dbContext.SaveChangesAsync(ct);

                return ApplicationResult<DatePlanDiaryNoteResponse>.Success(ToDiaryNoteResponse(note));
            },
            cancellationToken);
    }

    public async Task<ApplicationResult<bool>> DeleteDiaryNoteAsync(
        Guid userId,
        Guid datePlanId,
        Guid noteId,
        CancellationToken cancellationToken = default)
    {
        return await ExecuteDiaryMutationAsync(
            userId,
            datePlanId,
            noteId,
            async (plan, note, now, ct) =>
            {
                var includeTextInAudit = note.Visibility != DiaryVisibility.Private;
                var oldSnapshot = SerializeDiaryAuditSnapshot(note, includeTextInAudit);
                note.SoftDelete(now);

                _auditWriter.Stage(
                    userId,
                    "DatePlanDiaryNote.Deleted",
                    "DatePlanDiaryNote",
                    note.Id,
                    oldSnapshot,
                    JsonSerializer.Serialize(new { IsDeleted = true, DeletedAt = now }),
                    eventId: Guid.NewGuid());

                await _dbContext.SaveChangesAsync(ct);

                return ApplicationResult<bool>.Success(true, ApplicationResultStatus.NoContent);
            },
            cancellationToken);
    }

    private async Task<ApplicationResult<T>> ExecutePlanMutationAsync<T>(
        Guid userId,
        Guid datePlanId,
        Func<DatePlan, DateTime, CancellationToken, Task<ApplicationResult<T>>> action,
        CancellationToken cancellationToken,
        Func<bool>? notifyPiggyChanged = null)
    {
        var preLookup = await _dbContext.DatePlans
            .AsNoTracking()
            .Where(p => p.Id == datePlanId && !p.IsDeleted)
            .Select(p => new { p.Id, p.CoupleId })
            .FirstOrDefaultAsync(cancellationToken);

        if (preLookup is null)
        {
            return DatePlanNotFoundFailure<T>();
        }

        var isMember = await _dbContext.CoupleMembers
            .AsNoTracking()
            .AnyAsync(m => m.CoupleId == preLookup.CoupleId && m.UserId == userId, cancellationToken);

        if (!isMember)
        {
            return DatePlanNotFoundFailure<T>();
        }

        try
        {
            var result = await _transactionLockHelper.ExecuteWithCoupleLockAsync(
                preLookup.CoupleId,
                async ct =>
                {
                    _dbContext.ChangeTracker.Clear();

                    var isActiveMember = await _dbContext.CoupleMembers
                        .AsNoTracking()
                        .AnyAsync(m => m.CoupleId == preLookup.CoupleId
                                       && m.UserId == userId
                                       && m.Status == CoupleMemberStatus.Active, ct);

                    if (!isActiveMember)
                    {
                        return ApplicationResult<T>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.CoupleDisconnectedReadonly,
                            "Couple is disconnected, cannot perform write mutations.");
                    }

                    await AcquireDatePlanLockAsync(datePlanId, ct);

                    var plan = await _dbContext.DatePlans
                        .FirstOrDefaultAsync(p => p.Id == datePlanId && !p.IsDeleted, ct);

                    if (plan is null)
                    {
                        return DatePlanNotFoundFailure<T>();
                    }

                    var now = _timeProvider.GetUtcNow().UtcDateTime;
                    return await action(plan, now, ct);
                },
                cancellationToken);

            if (result.IsSuccess)
            {
                await NotifyDatePlanRealtimeAsync(
                    preLookup.CoupleId,
                    datePlanId,
                    "PlanUpdated",
                    notifyPiggyChanged?.Invoke() == true);
            }

            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return MapExceptionFailure<T>(ex);
        }
    }

    private async Task<ApplicationResult<T>> ExecuteDiaryMutationAsync<T>(
        Guid userId,
        Guid datePlanId,
        Guid noteId,
        Func<DatePlan, DatePlanDiaryNote, DateTime, CancellationToken, Task<ApplicationResult<T>>> action,
        CancellationToken cancellationToken)
    {
        // Visibility First (R3-01): check plan membership, visibility, and author-only BEFORE read-only status
        var prePlan = await _dbContext.DatePlans
            .AsNoTracking()
            .Where(p => p.Id == datePlanId && !p.IsDeleted)
            .Select(p => new { p.Id, p.CoupleId })
            .FirstOrDefaultAsync(cancellationToken);

        if (prePlan is null)
        {
            return DatePlanNotFoundFailure<T>();
        }

        var isMemberPre = await _dbContext.CoupleMembers
            .AsNoTracking()
            .AnyAsync(m => m.CoupleId == prePlan.CoupleId && m.UserId == userId, cancellationToken);

        if (!isMemberPre)
        {
            return DatePlanNotFoundFailure<T>();
        }

        var preNote = await _dbContext.DatePlanDiaryNotes
            .AsNoTracking()
            .Where(n => n.Id == noteId && n.DatePlanId == datePlanId && !n.IsDeleted && n.Status == DiaryNoteStatus.Active)
            .Select(n => new { n.Id, n.UserId, n.Visibility })
            .FirstOrDefaultAsync(cancellationToken);

        if (preNote is null)
        {
            return DiaryNoteNotFoundFailure<T>();
        }

        if (preNote.Visibility == DiaryVisibility.Private && preNote.UserId != userId)
        {
            return DiaryNoteNotFoundFailure<T>();
        }

        if (preNote.UserId != userId)
        {
            return DiaryNoteAuthorOnlyFailure<T>();
        }

        try
        {
            var strategy = _dbContext.Database.CreateExecutionStrategy();
            var txResult = await strategy.ExecuteAsync(async () =>
            {
                var existingTransaction = _dbContext.Database.CurrentTransaction;
                IDbContextTransaction? transaction = null;

                if (existingTransaction is null && _dbContext.Database.IsSqlServer())
                {
                    transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
                }

                try
                {
                    await _transactionLockHelper.AcquireCoupleLockAsync(prePlan.CoupleId, cancellationToken);
                    _dbContext.ChangeTracker.Clear();

                    var couple = await _dbContext.Couples
                        .AsNoTracking()
                        .FirstOrDefaultAsync(c => c.Id == prePlan.CoupleId && !c.IsDeleted, cancellationToken);

                    var member = await _dbContext.CoupleMembers
                        .AsNoTracking()
                        .FirstOrDefaultAsync(m => m.CoupleId == prePlan.CoupleId && m.UserId == userId, cancellationToken);

                    if (couple is null || member is null)
                    {
                        await RollbackIfOwnedAsync(transaction, cancellationToken);
                        return DatePlanNotFoundFailure<T>();
                    }

                    await AcquireDatePlanLockAsync(datePlanId, cancellationToken);

                    var plan = await _dbContext.DatePlans
                        .FirstOrDefaultAsync(p => p.Id == datePlanId && !p.IsDeleted, cancellationToken);

                    if (plan is null)
                    {
                        await RollbackIfOwnedAsync(transaction, cancellationToken);
                        return DatePlanNotFoundFailure<T>();
                    }

                    var note = await _dbContext.DatePlanDiaryNotes
                        .FirstOrDefaultAsync(
                            n => n.Id == noteId && n.DatePlanId == datePlanId && !n.IsDeleted && n.Status == DiaryNoteStatus.Active,
                            cancellationToken);

                    if (note is null)
                    {
                        await RollbackIfOwnedAsync(transaction, cancellationToken);
                        return DiaryNoteNotFoundFailure<T>();
                    }

                    // Re-verify R3-01 pipeline under lock: Visibility -> Author -> Read-Only
                    if (note.Visibility == DiaryVisibility.Private && note.UserId != userId)
                    {
                        await RollbackIfOwnedAsync(transaction, cancellationToken);
                        return DiaryNoteNotFoundFailure<T>();
                    }

                    if (note.UserId != userId)
                    {
                        await RollbackIfOwnedAsync(transaction, cancellationToken);
                        return DiaryNoteAuthorOnlyFailure<T>();
                    }

                    if (couple.Status != CoupleStatus.Active
                        || member.Status != CoupleMemberStatus.Active
                        || plan.Status == DatePlanStatus.Archived
                        || plan.Status != DatePlanStatus.Done)
                    {
                        await RollbackIfOwnedAsync(transaction, cancellationToken);
                        return ApplicationResult<T>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.DatePlanDiaryNoteReadonly,
                            "Diary note cannot be modified after couple disconnect or plan archive.");
                    }

                    var now = _timeProvider.GetUtcNow().UtcDateTime;
                    var result = await action(plan, note, now, cancellationToken);

                    if (result.IsSuccess)
                    {
                        if (transaction is not null)
                        {
                            await transaction.CommitAsync(cancellationToken);
                        }
                    }
                    else
                    {
                        await RollbackIfOwnedAsync(transaction, cancellationToken);
                    }

                    return result;
                }
                catch
                {
                    await RollbackIfOwnedAsync(transaction, CancellationToken.None);
                    throw;
                }
                finally
                {
                    if (transaction is not null)
                    {
                        await transaction.DisposeAsync();
                    }
                }
            });

            if (txResult.IsSuccess)
            {
                await NotifyDatePlanRealtimeAsync(prePlan.CoupleId, datePlanId, "DiaryUpdated", notifyPiggyChanged: false);
            }

            return txResult;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return MapExceptionFailure<T>(ex);
        }
    }

    private async Task AcquireDatePlanLockAsync(Guid datePlanId, CancellationToken cancellationToken)
    {
        if (_dbContext.Database.IsSqlServer())
        {
            const string sql = "SELECT Status FROM app.DatePlans WITH (UPDLOCK, ROWLOCK) WHERE Id = @p0 AND IsDeleted = 0";
            await _dbContext.Database
                .SqlQueryRaw<byte>(sql, datePlanId)
                .ToListAsync(cancellationToken);
        }
    }

    private async Task<PiggyBankGoal?> AcquireLockedLinkedPiggyGoalAsync(
        Guid datePlanId,
        CancellationToken cancellationToken)
    {
        if (_dbContext.Database.IsSqlServer())
        {
            return await _dbContext.PiggyBankGoals
                .FromSqlRaw(
                    "SELECT * FROM app.PiggyBankGoals WITH (UPDLOCK, ROWLOCK) WHERE DatePlanId = {0} AND IsDeleted = 0 AND Status <> 3",
                    datePlanId)
                .SingleOrDefaultAsync(cancellationToken);
        }

        return await _dbContext.PiggyBankGoals
            .SingleOrDefaultAsync(
                g => g.DatePlanId == datePlanId && !g.IsDeleted && g.Status != PiggyBankGoalStatus.Archived,
                cancellationToken);
    }

    private DateOnly ConvertUtcToPlanLocalDate(DateTime utcDateTime)
    {
        var timeZone = _datePlannerOptions.ResolveTimeZone();
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(NormalizeUtc(utcDateTime), timeZone));
    }

    private static string SerializeLinkedGoalAuditSnapshot(PiggyBankGoal goal)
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

    private async Task NotifyDatePlanRealtimeAsync(
        Guid coupleId,
        Guid datePlanId,
        string action,
        bool notifyPiggyChanged)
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

        IReadOnlyCollection<string> eventTypes = notifyPiggyChanged
            ? [RealtimeCoupleEvents.DatePlanChanged, RealtimeCoupleEvents.PiggyBankChanged]
            : [RealtimeCoupleEvents.DatePlanChanged];

        await _realtimeNotifier.NotifyEventsAsync(
            memberUserIds,
            eventTypes,
            new { coupleId, datePlanId, action },
            CancellationToken.None);
    }

    private async Task<ApplicationResult<T>?> EnsurePartnerEditAllowedAsync<T>(
        DatePlan plan,
        Guid userId,
        CancellationToken cancellationToken)
    {
        if (plan.CreatedByUserId == userId)
        {
            return null;
        }

        var setting = await _dbContext.CoupleSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.CoupleId == plan.CoupleId, cancellationToken);

        if (setting is not null && !setting.AllowPartnerEditDatePlan)
        {
            return ApplicationResult<T>.Failure(
                ApplicationResultStatus.Forbidden,
                ErrorCodes.DatePlanPartnerEditDisabled,
                "Partner editing of date plans is disabled by couple settings.");
        }

        return null;
    }

    private async Task<ApplicationResult<T>?> ValidateAndBindCoverFileAsync<T>(
        Guid fileId,
        Guid userId,
        Guid coupleId,
        Guid planId,
        CancellationToken cancellationToken)
    {
        try
        {
            await _fileStorageService.ValidateFileOwnershipAndPurposeAsync(
                fileId,
                FilePurpose.DatePlanCover,
                userId,
                cancellationToken);
        }
        catch (FileOperationException ex)
        {
            return ex.ToFailure<T>();
        }

        var file = await _dbContext.Files
            .FirstOrDefaultAsync(f => f.Id == fileId && !f.IsDeleted, cancellationToken);

        file?.MarkBound(coupleId, planId);
        return null;
    }

    private sealed record ValidatedPlanInput(
        string Title,
        string? Description,
        DateTime PlannedAtUtc,
        string? LocationName,
        IReadOnlyList<string> Locations,
        decimal? BudgetAmount,
        string? CurrencyCode,
        Guid? CoverFileId);

    private static ApplicationResult<ValidatedPlanInput> ValidatePlanInput(
        string? title,
        string? description,
        DateTime? plannedAt,
        string? locationName,
        IReadOnlyList<string>? locations,
        decimal? budgetAmount,
        string? currencyCode,
        Guid? coverFileId)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return ApplicationResult<ValidatedPlanInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "Title is required.",
                "title");
        }

        var trimmedTitle = title.Trim();
        if (trimmedTitle.Length > MaxPlanTitleLength)
        {
            return ApplicationResult<ValidatedPlanInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationMaxLength,
                $"Title cannot exceed {MaxPlanTitleLength} characters.",
                "title");
        }

        var normalizedDescription = NormalizeOptional(description);
        if (normalizedDescription is not null && normalizedDescription.Length > MaxPlanDescriptionLength)
        {
            return ApplicationResult<ValidatedPlanInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationMaxLength,
                $"Description cannot exceed {MaxPlanDescriptionLength} characters.",
                "description");
        }

        if (!plannedAt.HasValue || plannedAt.Value == default)
        {
            return ApplicationResult<ValidatedPlanInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "PlannedAt is required.",
                "plannedAt");
        }

        var locationResult = NormalizeLocations(locationName, locations);
        if (!locationResult.IsSuccess || locationResult.Value is null)
        {
            return ApplicationResult<ValidatedPlanInput>.Failure(
                locationResult.Status,
                locationResult.Error!.Code,
                locationResult.Error.Message,
                locationResult.Error.Field);
        }

        var normalizedLocations = locationResult.Value;
        var primaryLocation = normalizedLocations.Count > 0 ? normalizedLocations[0] : null;

        var normalizedCurrency = NormalizeOptional(currencyCode);
        if (budgetAmount.HasValue != (normalizedCurrency is not null))
        {
            return ApplicationResult<ValidatedPlanInput>.Failure(
                ApplicationResultStatus.UnprocessableEntity,
                ErrorCodes.ValidationInvalidFormat,
                "budgetAmount and currencyCode must both be provided or both be null.",
                budgetAmount.HasValue ? "currencyCode" : "budgetAmount");
        }

        if (budgetAmount.HasValue)
        {
            if (budgetAmount.Value <= 0m || budgetAmount.Value > MaxBudgetAmount)
            {
                return ApplicationResult<ValidatedPlanInput>.Failure(
                    ApplicationResultStatus.UnprocessableEntity,
                    ErrorCodes.ValidationOutOfRange,
                    "budgetAmount must be greater than 0.",
                    "budgetAmount");
            }

            if (decimal.Round(budgetAmount.Value, 2) != budgetAmount.Value)
            {
                return ApplicationResult<ValidatedPlanInput>.Failure(
                    ApplicationResultStatus.UnprocessableEntity,
                    ErrorCodes.ValidationInvalidFormat,
                    "budgetAmount cannot have more than 2 decimal places.",
                    "budgetAmount");
            }

            if (normalizedCurrency!.Length != 3 || !normalizedCurrency.All(static c => c is >= 'A' and <= 'Z'))
            {
                return ApplicationResult<ValidatedPlanInput>.Failure(
                    ApplicationResultStatus.UnprocessableEntity,
                    ErrorCodes.ValidationInvalidFormat,
                    "currencyCode must be exactly 3 uppercase letters (ISO 4217).",
                    "currencyCode");
            }
        }

        if (coverFileId == Guid.Empty)
        {
            return ApplicationResult<ValidatedPlanInput>.Failure(
                ApplicationResultStatus.UnprocessableEntity,
                ErrorCodes.FileAttachInvalidProvenance,
                "coverFileId cannot be an empty GUID.",
                "coverFileId");
        }

        return ApplicationResult<ValidatedPlanInput>.Success(new ValidatedPlanInput(
            trimmedTitle,
            normalizedDescription,
            NormalizeUtc(plannedAt.Value),
            primaryLocation,
            normalizedLocations,
            budgetAmount,
            normalizedCurrency,
            coverFileId));
    }

    private static ApplicationResult<IReadOnlyList<string>> NormalizeLocations(
        string? singleLocationName,
        IReadOnlyList<string>? rawLocations)
    {
        const int maxLocationsPerPlan = 30;
        var hasLocationsArray = rawLocations is not null;

        var items = hasLocationsArray
            ? rawLocations!
                .Where(static item => !string.IsNullOrWhiteSpace(item))
                .Select(static item => item.Trim())
                .ToArray()
            : Array.Empty<string>();

        // Legacy single-field fallback when client omits Locations or sends an empty list alongside LocationName.
        if (items.Length == 0)
        {
            var single = NormalizeOptional(singleLocationName);
            if (single is not null)
            {
                items = [single];
            }
        }

        if (items.Length > maxLocationsPerPlan)
        {
            return ApplicationResult<IReadOnlyList<string>>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationOutOfRange,
                $"Cannot specify more than {maxLocationsPerPlan} locations.",
                "locations");
        }

        var errorField = hasLocationsArray ? "locations" : "locationName";
        foreach (var item in items)
        {
            if (item.Length > MaxLocationNameLength)
            {
                return ApplicationResult<IReadOnlyList<string>>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.ValidationMaxLength,
                    $"Location name cannot exceed {MaxLocationNameLength} characters.",
                    errorField);
            }
        }

        return ApplicationResult<IReadOnlyList<string>>.Success(items);
    }

    private async Task<IReadOnlyList<string>> ReplacePlanLocationsAsync(
        Guid datePlanId,
        IReadOnlyList<string> newLocations,
        CancellationToken cancellationToken)
    {
        var existing = await _dbContext.DatePlanLocations
            .Where(l => l.DatePlanId == datePlanId)
            .OrderBy(l => l.SortOrder)
            .ThenBy(l => l.Id)
            .ToListAsync(cancellationToken);

        var previousNames = existing.Select(l => l.Name).ToArray();
        if (existing.Count > 0)
        {
            _dbContext.DatePlanLocations.RemoveRange(existing);
        }

        for (var i = 0; i < newLocations.Count; i++)
        {
            _dbContext.DatePlanLocations.Add(DatePlanLocation.Create(datePlanId, newLocations[i], i));
        }

        return previousNames;
    }

    private sealed record ValidatedActivityInput(
        string Title,
        TimeOnly StartTime,
        TimeOnly? EndTime,
        string? Description,
        string? LocationName,
        int? SortOrder);

    private ApplicationResult<ValidatedActivityInput> ValidateActivityInput(
        string? title,
        string? startTimeRaw,
        string? endTimeRaw,
        string? description,
        string? locationName,
        int? sortOrder,
        string? legacyStartAt,
        string? legacyEndAt)
    {
        if (!string.IsNullOrWhiteSpace(legacyStartAt) || !string.IsNullOrWhiteSpace(legacyEndAt))
        {
            return ApplicationResult<ValidatedActivityInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "startAt and endAt timestamps are not supported; use local startTime and endTime in HH:mm:ss format.",
                !string.IsNullOrWhiteSpace(legacyStartAt) ? "startAt" : "endAt");
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            return ApplicationResult<ValidatedActivityInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "Activity title is required.",
                "title");
        }

        var trimmedTitle = title.Trim();
        if (trimmedTitle.Length > MaxActivityTitleLength)
        {
            return ApplicationResult<ValidatedActivityInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationMaxLength,
                $"Activity title cannot exceed {MaxActivityTitleLength} characters.",
                "title");
        }

        if (string.IsNullOrWhiteSpace(startTimeRaw))
        {
            return ApplicationResult<ValidatedActivityInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "startTime is required.",
                "startTime");
        }

        if (!TimeOnly.TryParseExact(
                startTimeRaw.Trim(),
                "HH:mm:ss",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var startTime))
        {
            return ApplicationResult<ValidatedActivityInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                $"startTime must be in HH:mm:ss local time format (00:00:00 to 23:59:59, {_datePlannerOptions.TimeZoneId}).",
                "startTime");
        }

        TimeOnly? endTime = null;
        if (!string.IsNullOrWhiteSpace(endTimeRaw))
        {
            if (!TimeOnly.TryParseExact(
                    endTimeRaw.Trim(),
                    "HH:mm:ss",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var parsedEndTime))
            {
                return ApplicationResult<ValidatedActivityInput>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.ValidationInvalidFormat,
                    $"endTime must be in HH:mm:ss local time format (00:00:00 to 23:59:59, {_datePlannerOptions.TimeZoneId}).",
                    "endTime");
            }

            if (parsedEndTime < startTime)
            {
                return ApplicationResult<ValidatedActivityInput>.Failure(
                    ApplicationResultStatus.UnprocessableEntity,
                    ErrorCodes.ValidationOutOfRange,
                    "endTime cannot be earlier than startTime; overnight activities are not supported.",
                    "endTime");
            }

            endTime = parsedEndTime;
        }

        var normalizedDescription = NormalizeOptional(description);
        if (normalizedDescription is not null && normalizedDescription.Length > MaxActivityDescriptionLength)
        {
            return ApplicationResult<ValidatedActivityInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationMaxLength,
                $"Activity description cannot exceed {MaxActivityDescriptionLength} characters.",
                "description");
        }

        var normalizedLocation = NormalizeOptional(locationName);
        if (normalizedLocation is not null && normalizedLocation.Length > MaxLocationNameLength)
        {
            return ApplicationResult<ValidatedActivityInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationMaxLength,
                $"Activity locationName cannot exceed {MaxLocationNameLength} characters.",
                "locationName");
        }

        if (sortOrder.HasValue && sortOrder.Value < 0)
        {
            return ApplicationResult<ValidatedActivityInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationOutOfRange,
                "sortOrder must be greater than or equal to 0.",
                "sortOrder");
        }

        return ApplicationResult<ValidatedActivityInput>.Success(new ValidatedActivityInput(
            trimmedTitle,
            startTime,
            endTime,
            normalizedDescription,
            normalizedLocation,
            sortOrder));
    }

    private sealed record ValidatedChecklistInput(string Text, int? SortOrder);

    private static ApplicationResult<ValidatedChecklistInput> ValidateChecklistInput(
        string? title,
        string? text,
        int? sortOrder)
    {
        var normalizedTitle = NormalizeOptional(title);
        var normalizedText = NormalizeOptional(text);

        if (normalizedTitle is not null && normalizedText is not null
            && !string.Equals(normalizedTitle, normalizedText, StringComparison.Ordinal))
        {
            return ApplicationResult<ValidatedChecklistInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "Conflicting title and text values were provided.",
                "title");
        }

        var effectiveText = normalizedTitle ?? normalizedText;
        if (effectiveText is null)
        {
            return ApplicationResult<ValidatedChecklistInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "Checklist item title is required.",
                "title");
        }

        if (effectiveText.Length > MaxChecklistTextLength)
        {
            return ApplicationResult<ValidatedChecklistInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationMaxLength,
                $"Checklist item title cannot exceed {MaxChecklistTextLength} characters.",
                "title");
        }

        if (sortOrder.HasValue && sortOrder.Value < 0)
        {
            return ApplicationResult<ValidatedChecklistInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationOutOfRange,
                "sortOrder must be greater than or equal to 0.",
                "sortOrder");
        }

        return ApplicationResult<ValidatedChecklistInput>.Success(new ValidatedChecklistInput(effectiveText, sortOrder));
    }

    private sealed record ValidatedDiaryNoteInput(
        string Content,
        string? Mood,
        DiaryVisibility? Visibility);

    private static ApplicationResult<ValidatedDiaryNoteInput> ValidateDiaryNoteInput(
        string? content,
        string? mood,
        string? visibilityRaw,
        DiaryVisibility? defaultVisibility)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return ApplicationResult<ValidatedDiaryNoteInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "Diary note content is required.",
                "content");
        }

        var trimmedContent = content.Trim();
        if (trimmedContent.Length > MaxDiaryContentLength)
        {
            return ApplicationResult<ValidatedDiaryNoteInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationMaxLength,
                $"Diary note content cannot exceed {MaxDiaryContentLength} characters.",
                "content");
        }

        var normalizedMood = NormalizeOptional(mood);
        if (normalizedMood is not null && normalizedMood.Length > MaxDiaryMoodLength)
        {
            return ApplicationResult<ValidatedDiaryNoteInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationMaxLength,
                $"Mood cannot exceed {MaxDiaryMoodLength} characters.",
                "mood");
        }

        DiaryVisibility? parsedVisibility = defaultVisibility;
        if (!string.IsNullOrWhiteSpace(visibilityRaw))
        {
            if (!TryParseDiaryVisibility(visibilityRaw, out var v))
            {
                return ApplicationResult<ValidatedDiaryNoteInput>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.ValidationInvalidFormat,
                    "Visibility must be CoupleOnly or Private.",
                    "visibility");
            }

            parsedVisibility = v;
        }

        return ApplicationResult<ValidatedDiaryNoteInput>.Success(
            new ValidatedDiaryNoteInput(trimmedContent, normalizedMood, parsedVisibility));
    }

    private sealed record PlanSummaryCounts(
        Dictionary<Guid, int> ActivityCounts,
        Dictionary<Guid, int> ChecklistTotalCounts,
        Dictionary<Guid, int> ChecklistCompletedCounts,
        Dictionary<Guid, int> VisibleDiaryCounts,
        Dictionary<Guid, IReadOnlyList<string>> LocationsByPlanId,
        Dictionary<Guid, LinkedPiggyGoalSummary> LinkedPiggyGoalsByPlanId);

    private async Task<PlanSummaryCounts> LoadPlanSummaryCountsAsync(
        Guid[] planIds,
        Guid currentUserId,
        CancellationToken cancellationToken)
    {
        if (planIds.Length == 0)
        {
            return new PlanSummaryCounts(
                new Dictionary<Guid, int>(),
                new Dictionary<Guid, int>(),
                new Dictionary<Guid, int>(),
                new Dictionary<Guid, int>(),
                new Dictionary<Guid, IReadOnlyList<string>>(),
                new Dictionary<Guid, LinkedPiggyGoalSummary>());
        }

        var activityCounts = await _dbContext.DatePlanActivities
            .AsNoTracking()
            .Where(a => planIds.Contains(a.DatePlanId))
            .GroupBy(a => a.DatePlanId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);

        var checklistStats = await _dbContext.DatePlanChecklistItems
            .AsNoTracking()
            .Where(i => planIds.Contains(i.DatePlanId))
            .GroupBy(i => i.DatePlanId)
            .Select(g => new
            {
                g.Key,
                Total = g.Count(),
                Completed = g.Count(i => i.IsCompleted)
            })
            .ToListAsync(cancellationToken);

        var checklistTotals = checklistStats.ToDictionary(x => x.Key, x => x.Total);
        var checklistCompleted = checklistStats.ToDictionary(x => x.Key, x => x.Completed);

        var visibleDiaryCounts = await _dbContext.DatePlanDiaryNotes
            .AsNoTracking()
            .Where(n => planIds.Contains(n.DatePlanId)
                        && !n.IsDeleted
                        && n.Status == DiaryNoteStatus.Active
                        && (n.Visibility == DiaryVisibility.CoupleOnly
                            || (n.Visibility == DiaryVisibility.Private && n.UserId == currentUserId)))
            .GroupBy(n => n.DatePlanId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);

        var locationRows = await _dbContext.DatePlanLocations
            .AsNoTracking()
            .Where(l => planIds.Contains(l.DatePlanId))
            .OrderBy(l => l.DatePlanId)
            .ThenBy(l => l.SortOrder)
            .ThenBy(l => l.Id)
            .Select(l => new { l.DatePlanId, l.Name })
            .ToListAsync(cancellationToken);

        var locationsByPlanId = locationRows
            .GroupBy(l => l.DatePlanId)
            .ToDictionary(
                g => g.Key,
                IReadOnlyList<string> (g) => g.Select(x => x.Name).ToArray());

        var linkedGoals = await _dbContext.PiggyBankGoals
            .AsNoTracking()
            .Where(g => g.DatePlanId.HasValue
                        && planIds.Contains(g.DatePlanId.Value)
                        && !g.IsDeleted
                        && g.Status != PiggyBankGoalStatus.Archived)
            .ToListAsync(cancellationToken);

        var linkedPiggyGoalsByPlanId = linkedGoals
            .GroupBy(g => g.DatePlanId!.Value)
            .ToDictionary(g => g.Key, g => ToLinkedPiggySummary(g.First())!);

        return new PlanSummaryCounts(
            activityCounts,
            checklistTotals,
            checklistCompleted,
            visibleDiaryCounts,
            locationsByPlanId,
            linkedPiggyGoalsByPlanId);
    }

    private async Task<DatePlanDetailResponse> BuildDetailResponseAsync(
        DatePlan plan,
        Guid currentUserId,
        CancellationToken cancellationToken)
    {
        var activities = await _dbContext.DatePlanActivities
            .AsNoTracking()
            .Where(a => a.DatePlanId == plan.Id)
            .OrderBy(a => a.SortOrder)
            .ThenBy(a => a.StartTime)
            .ThenBy(a => a.Id)
            .ToListAsync(cancellationToken);

        var checklistItems = await _dbContext.DatePlanChecklistItems
            .AsNoTracking()
            .Where(i => i.DatePlanId == plan.Id)
            .OrderBy(i => i.SortOrder)
            .ThenBy(i => i.Id)
            .ToListAsync(cancellationToken);

        var diaryNotes = await _dbContext.DatePlanDiaryNotes
            .AsNoTracking()
            .Where(n => n.DatePlanId == plan.Id
                        && !n.IsDeleted
                        && n.Status == DiaryNoteStatus.Active
                        && (n.Visibility == DiaryVisibility.CoupleOnly
                            || (n.Visibility == DiaryVisibility.Private && n.UserId == currentUserId)))
            .OrderBy(n => n.WrittenAt)
            .ThenBy(n => n.Id)
            .ToListAsync(cancellationToken);

        var locationNames = await _dbContext.DatePlanLocations
            .AsNoTracking()
            .Where(l => l.DatePlanId == plan.Id)
            .OrderBy(l => l.SortOrder)
            .ThenBy(l => l.Id)
            .Select(l => l.Name)
            .ToListAsync(cancellationToken);

        var linkedGoalEntity = await _dbContext.PiggyBankGoals
            .AsNoTracking()
            .FirstOrDefaultAsync(
                g => g.DatePlanId == plan.Id && !g.IsDeleted && g.Status != PiggyBankGoalStatus.Archived,
                cancellationToken);

        IReadOnlyList<string> resolvedLocations = locationNames.Count > 0
            ? locationNames
            : (plan.LocationName is not null ? [plan.LocationName] : Array.Empty<string>());

        var timeZone = _datePlannerOptions.ResolveTimeZone();
        var plannedAtUtc = NormalizeUtc(plan.PlannedAt);
        var localDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(plannedAtUtc, timeZone));

        return new DatePlanDetailResponse(
            plan.Id,
            plan.CoupleId,
            plan.Title,
            plan.Description,
            plannedAtUtc,
            localDate,
            _datePlannerOptions.TimeZoneId,
            plan.LocationName,
            plan.BudgetAmount,
            plan.CurrencyCode,
            plan.CoverFileId,
            plan.CoverFileId.HasValue ? $"/api/files/{plan.CoverFileId.Value}/content" : null,
            plan.Status.ToString(),
            plan.ProgressPercent,
            plan.CreatedByUserId,
            plan.UpdatedByUserId,
            NormalizeUtc(plan.CreatedAt),
            NormalizeUtc(plan.UpdatedAt),
            activities.Select(ToActivityResponse).ToArray(),
            checklistItems.Select(i => ToChecklistItemResponse(i, plan.ProgressPercent)).ToArray(),
            diaryNotes.Select(ToDiaryNoteResponse).ToArray(),
            resolvedLocations,
            ToLinkedPiggySummary(linkedGoalEntity));
    }

    private DatePlanSummaryResponse ToSummaryResponse(
        DatePlan plan,
        PlanSummaryCounts counts,
        TimeZoneInfo timeZone)
    {
        var plannedAtUtc = NormalizeUtc(plan.PlannedAt);
        var localDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(plannedAtUtc, timeZone));
        IReadOnlyList<string> resolvedLocations =
            counts.LocationsByPlanId.TryGetValue(plan.Id, out var locs) && locs.Count > 0
                ? locs
                : (plan.LocationName is not null ? [plan.LocationName] : Array.Empty<string>());
        counts.LinkedPiggyGoalsByPlanId.TryGetValue(plan.Id, out var linkedGoal);

        return new DatePlanSummaryResponse(
            plan.Id,
            plan.CoupleId,
            plan.Title,
            plan.Description,
            plannedAtUtc,
            localDate,
            _datePlannerOptions.TimeZoneId,
            plan.LocationName,
            plan.BudgetAmount,
            plan.CurrencyCode,
            plan.CoverFileId,
            plan.CoverFileId.HasValue ? $"/api/files/{plan.CoverFileId.Value}/content" : null,
            plan.Status.ToString(),
            plan.ProgressPercent,
            plan.CreatedByUserId,
            plan.UpdatedByUserId,
            NormalizeUtc(plan.CreatedAt),
            NormalizeUtc(plan.UpdatedAt),
            counts.ActivityCounts.TryGetValue(plan.Id, out var aCount) ? aCount : 0,
            counts.ChecklistTotalCounts.TryGetValue(plan.Id, out var cTotal) ? cTotal : 0,
            counts.ChecklistCompletedCounts.TryGetValue(plan.Id, out var cDone) ? cDone : 0,
            counts.VisibleDiaryCounts.TryGetValue(plan.Id, out var dCount) ? dCount : 0,
            resolvedLocations,
            linkedGoal);
    }

    private static LinkedPiggyGoalSummary? ToLinkedPiggySummary(PiggyBankGoal? goal)
    {
        if (goal is null || goal.IsDeleted || goal.Status == PiggyBankGoalStatus.Archived)
        {
            return null;
        }

        return new LinkedPiggyGoalSummary(
            goal.Id,
            goal.CurrentAmount,
            goal.TargetAmount,
            goal.CurrencyCode,
            goal.Status.ToString());
    }

    private static DatePlanActivityResponse ToActivityResponse(DatePlanActivity activity)
    {
        return new DatePlanActivityResponse(
            activity.Id,
            activity.DatePlanId,
            activity.StartTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
            activity.EndTime?.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
            activity.Title,
            activity.Description,
            activity.LocationName,
            activity.SortOrder);
    }

    private static DatePlanChecklistItemResponse ToChecklistItemResponse(
        DatePlanChecklistItem item,
        byte progressPercent)
    {
        return new DatePlanChecklistItemResponse(
            item.Id,
            item.DatePlanId,
            item.Text,
            item.IsCompleted,
            NormalizeUtc(item.CompletedAt),
            item.SortOrder,
            progressPercent);
    }

    private static DatePlanDiaryNoteResponse ToDiaryNoteResponse(DatePlanDiaryNote note)
    {
        return new DatePlanDiaryNoteResponse(
            note.Id,
            note.DatePlanId,
            note.UserId,
            note.Mood,
            note.Content,
            note.Visibility.ToString(),
            NormalizeUtc(note.WrittenAt),
            NormalizeUtc(note.UpdatedAt));
    }

    private static byte CalculateProgressPercent(IReadOnlyCollection<DatePlanChecklistItem> items)
    {
        if (items.Count == 0)
        {
            return 0;
        }

        var completedCount = items.Count(i => i.IsCompleted);
        var rounded = (int)Math.Round(completedCount * 100m / items.Count, 0, MidpointRounding.AwayFromZero);
        return (byte)Math.Clamp(rounded, 0, 100);
    }

    private static IQueryable<DatePlan> ApplySorting(IQueryable<DatePlan> query, string sortBy, bool ascending)
    {
        return sortBy.ToLowerInvariant() switch
        {
            "createdat" => ascending
                ? query.OrderBy(p => p.CreatedAt).ThenBy(p => p.Id)
                : query.OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id),
            "updatedat" => ascending
                ? query.OrderBy(p => p.UpdatedAt ?? p.CreatedAt).ThenBy(p => p.Id)
                : query.OrderByDescending(p => p.UpdatedAt ?? p.CreatedAt).ThenByDescending(p => p.Id),
            "title" => ascending
                ? query.OrderBy(p => p.Title).ThenBy(p => p.Id)
                : query.OrderByDescending(p => p.Title).ThenByDescending(p => p.Id),
            "status" => ascending
                ? query.OrderBy(p => p.Status).ThenBy(p => p.PlannedAt).ThenBy(p => p.Id)
                : query.OrderByDescending(p => p.Status).ThenByDescending(p => p.PlannedAt).ThenByDescending(p => p.Id),
            "progresspercent" => ascending
                ? query.OrderBy(p => p.ProgressPercent).ThenBy(p => p.PlannedAt).ThenBy(p => p.Id)
                : query.OrderByDescending(p => p.ProgressPercent).ThenByDescending(p => p.PlannedAt).ThenByDescending(p => p.Id),
            _ => ascending
                ? query.OrderBy(p => p.PlannedAt).ThenBy(p => p.CreatedAt).ThenBy(p => p.Id)
                : query.OrderByDescending(p => p.PlannedAt).ThenByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id)
        };
    }

    private static DateTime ConvertLocalDateStartToUtc(DateOnly localDate, TimeZoneInfo timeZone)
    {
        var localUnspecified = DateTime.SpecifyKind(localDate.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified);
        return DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeToUtc(localUnspecified, timeZone), DateTimeKind.Utc);
    }

    private static bool TryConvertLocalDateStartToUtc(DateOnly localDate, TimeZoneInfo timeZone, out DateTime utcDateTime)
    {
        var localUnspecified = DateTime.SpecifyKind(localDate.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified);
        var offset = timeZone.GetUtcOffset(localUnspecified);
        if (localUnspecified.Ticks < offset.Ticks)
        {
            utcDateTime = DateTime.MinValue;
            return false;
        }

        utcDateTime = DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeToUtc(localUnspecified, timeZone), DateTimeKind.Utc);
        return true;
    }

    private static DateTime NormalizeUtc(DateTime value) => UtcDateTimeHelper.NormalizeUtc(value);

    private static DateTime? NormalizeUtc(DateTime? value) => UtcDateTimeHelper.NormalizeUtc(value);

    private static bool TryParseDatePlanStatus(string raw, out DatePlanStatus status)
    {
        status = default;
        var trimmed = raw.Trim();
        foreach (var candidate in Enum.GetValues<DatePlanStatus>())
        {
            if (string.Equals(trimmed, candidate.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                status = candidate;
                return true;
            }
        }
        return false;
    }

    private static bool TryParseDiaryVisibility(string raw, out DiaryVisibility visibility)
    {
        visibility = default;
        var trimmed = raw.Trim();
        if (string.Equals(trimmed, nameof(DiaryVisibility.CoupleOnly), StringComparison.OrdinalIgnoreCase))
        {
            visibility = DiaryVisibility.CoupleOnly;
            return true;
        }

        if (string.Equals(trimmed, nameof(DiaryVisibility.Private), StringComparison.OrdinalIgnoreCase))
        {
            visibility = DiaryVisibility.Private;
            return true;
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

    private static string SerializePlanAuditSnapshot(
        DatePlan plan,
        IReadOnlyList<string>? locations = null)
    {
        return JsonSerializer.Serialize(new
        {
            plan.CoupleId,
            plan.Title,
            plan.Description,
            plan.PlannedAt,
            plan.LocationName,
            Locations = locations is not null && locations.Count > 0
                ? locations
                : (plan.LocationName is not null ? [plan.LocationName] : Array.Empty<string>()),
            plan.BudgetAmount,
            plan.CurrencyCode,
            plan.CoverFileId,
            Status = plan.Status.ToString(),
            plan.ProgressPercent
        });
    }

    private static string SerializeActivityAuditSnapshot(DatePlanActivity activity)
    {
        return JsonSerializer.Serialize(new
        {
            activity.DatePlanId,
            StartTime = activity.StartTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
            EndTime = activity.EndTime?.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
            activity.Title,
            activity.Description,
            activity.LocationName,
            activity.SortOrder
        });
    }

    private static string SerializeDiaryAuditSnapshot(DatePlanDiaryNote note, bool includeText)
    {
        if (!includeText)
        {
            return JsonSerializer.Serialize(new
            {
                note.DatePlanId,
                Visibility = note.Visibility.ToString(),
                HasMood = note.Mood is not null,
                note.WrittenAt
            });
        }

        return JsonSerializer.Serialize(new
        {
            note.DatePlanId,
            Visibility = note.Visibility.ToString(),
            note.Mood,
            note.Content,
            note.WrittenAt
        });
    }

    private static async Task RollbackIfOwnedAsync(
        IDbContextTransaction? transaction,
        CancellationToken cancellationToken)
    {
        if (transaction is not null)
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
    }

    private ApplicationResult<T> MapExceptionFailure<T>(Exception ex)
    {
        var status = _dbExceptionMapper.GetStatusCode(ex);
        var error = _dbExceptionMapper.Map(ex, ErrorCodes.DatePlanConcurrencyConflict);
        if (error.Code == ErrorCodes.FileAttachInvalidProvenance)
        {
            status = ApplicationResultStatus.UnprocessableEntity;
        }

        if (status == ApplicationResultStatus.InternalServerError)
        {
            _logger.LogError(ex, "Unexpected error in {ServiceName}.", nameof(DatePlanService));
        }

        return ApplicationResult<T>.Failure(status, error.Code, error.Message, error.Field);
    }

    private static ApplicationResult<T> DatePlanNotFoundFailure<T>()
    {
        return ApplicationResult<T>.Failure(
            ApplicationResultStatus.NotFound,
            ErrorCodes.DatePlanNotFound,
            "Date plan was not found.");
    }

    private static ApplicationResult<T> ChecklistMutationBlockedFailure<T>()
    {
        return ApplicationResult<T>.Failure(
            ApplicationResultStatus.Conflict,
            ErrorCodes.DatePlanChecklistMutationBlocked,
            "Checklist items can only be modified when the date plan is Draft or Planned.");
    }

    private static ApplicationResult<T> DiaryNoteNotFoundFailure<T>()
    {
        return ApplicationResult<T>.Failure(
            ApplicationResultStatus.NotFound,
            ErrorCodes.DatePlanDiaryNoteNotFound,
            "Date plan diary note was not found.");
    }

    private Task<bool> GetAllowOverTargetContributionAsync(CancellationToken cancellationToken)
    {
        return _appSettingReader is not null
            ? _appSettingReader.GetBoolAsync(
                AppSettingKeys.PiggyBankAllowOverTargetContribution,
                _piggyBankOptions.AllowOverTargetContribution,
                cancellationToken)
            : Task.FromResult(_piggyBankOptions.AllowOverTargetContribution);
    }

    private static ApplicationResult<T> DiaryNoteAuthorOnlyFailure<T>()
    {
        return ApplicationResult<T>.Failure(
            ApplicationResultStatus.Forbidden,
            ErrorCodes.DatePlanDiaryNoteAuthorOnly,
            "Only the author can modify or delete this diary note.");
    }
}
