using System.Text.Json;
using DatingWeb.Application.Common;
using DatingWeb.Application.Food;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Food;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DatingWeb.Infrastructure.Food;

public sealed class FoodService : IFoodService
{
    private const int MaxFoodNameLength = 150;
    private const int MaxFoodColorLength = 20;
    private const int MaxSpinNoteLength = 500;
    private const int MaxListItemsLimit = 200;
    private const string SpinOperationName = "FoodRoulette.Spin";

    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly HashSet<string> AllowedFoodSortFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "name",
        "createdAt",
        "updatedAt",
        "isActive"
    };

    private static readonly HashSet<string> AllowedSpinSortFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "resultAt",
        "selectedFoodItemNameSnapshot"
    };

    private readonly DatingWebDbContext _dbContext;
    private readonly ICoupleAccessGuard _coupleAccessGuard;
    private readonly ITransactionLockHelper _transactionLockHelper;
    private readonly IIdempotencyService _idempotencyService;
    private readonly IAuditWriter _auditWriter;
    private readonly IDbExceptionMapper _dbExceptionMapper;
    private readonly IFoodRouletteRandomizer _randomizer;
    private readonly PagingOptions _pagingOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<FoodService> _logger;

    public FoodService(
        DatingWebDbContext dbContext,
        ICoupleAccessGuard coupleAccessGuard,
        ITransactionLockHelper transactionLockHelper,
        IIdempotencyService idempotencyService,
        IAuditWriter auditWriter,
        IDbExceptionMapper dbExceptionMapper,
        IFoodRouletteRandomizer randomizer,
        PagingOptions pagingOptions,
        TimeProvider timeProvider,
        ILogger<FoodService>? logger = null)
    {
        _dbContext = dbContext;
        _coupleAccessGuard = coupleAccessGuard;
        _transactionLockHelper = transactionLockHelper;
        _idempotencyService = idempotencyService;
        _auditWriter = auditWriter;
        _dbExceptionMapper = dbExceptionMapper;
        _randomizer = randomizer;
        _pagingOptions = pagingOptions;
        _timeProvider = timeProvider;
        _logger = logger ?? NullLogger<FoodService>.Instance;
    }

    public async Task<ApplicationResult<IReadOnlyList<FoodCategoryResponse>>> GetCategoriesAsync(
        CancellationToken cancellationToken = default)
    {
        var categories = await _dbContext.FoodCategories
            .AsNoTracking()
            .Where(c => c.IsActive)
            .OrderBy(c => c.SortOrder)
            .ThenBy(c => c.Name)
            .ThenBy(c => c.Code)
            .ThenBy(c => c.Id)
            .Select(c => new FoodCategoryResponse(c.Id, c.Code, c.Name, c.IsActive))
            .ToListAsync(cancellationToken);

        return ApplicationResult<IReadOnlyList<FoodCategoryResponse>>.Success(categories);
    }

    public async Task<ApplicationResult<IReadOnlyList<FoodItemResponse>>> ListItemsAsync(
        Guid userId,
        FoodItemQuery query,
        CancellationToken cancellationToken = default)
    {
        if (query.CategoryId == Guid.Empty)
        {
            return ApplicationResult<IReadOnlyList<FoodItemResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "categoryId cannot be an empty GUID.",
                "categoryId");
        }

        if (query.CoupleId == Guid.Empty)
        {
            return ApplicationResult<IReadOnlyList<FoodItemResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "coupleId cannot be an empty GUID.",
                "coupleId");
        }

        var sortBy = string.IsNullOrWhiteSpace(query.SortBy) ? "createdAt" : query.SortBy.Trim();
        if (!AllowedFoodSortFields.Contains(sortBy))
        {
            return ApplicationResult<IReadOnlyList<FoodItemResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "sortBy must be one of name, createdAt, updatedAt, isActive.",
                "sortBy");
        }

        var sortDirection = string.IsNullOrWhiteSpace(query.SortDirection) ? "desc" : query.SortDirection.Trim();
        if (!IsValidSortDirection(sortDirection))
        {
            return ApplicationResult<IReadOnlyList<FoodItemResponse>>.Failure(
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
            return ApplicationResult<IReadOnlyList<FoodItemResponse>>.Failure(
                accessResult.ErrorStatus ?? ApplicationResultStatus.NotFound,
                accessResult.ErrorCode ?? ErrorCodes.CoupleNotFound,
                accessResult.ErrorMessage ?? "Couple not found.");
        }

        var coupleId = accessResult.CoupleId.Value;

        IQueryable<FoodItem> itemsQuery = _dbContext.FoodItems
            .AsNoTracking()
            .Where(f => f.CoupleId == coupleId && !f.IsDeleted);

        if (query.CategoryId.HasValue)
        {
            itemsQuery = itemsQuery.Where(f => f.CategoryId == query.CategoryId.Value);
        }

        if (query.IsActive.HasValue)
        {
            itemsQuery = itemsQuery.Where(f => f.IsActive == query.IsActive.Value);
        }

        var searchTerm = NormalizeOptional(query.Search ?? query.Keyword);
        if (searchTerm is not null)
        {
            itemsQuery = itemsQuery.Where(f => f.Name.Contains(searchTerm));
        }

        var ascending = string.Equals(sortDirection, "asc", StringComparison.OrdinalIgnoreCase);
        itemsQuery = ApplyFoodItemSorting(itemsQuery, sortBy, ascending);

        var items = await itemsQuery
            .Take(MaxListItemsLimit)
            .ToListAsync(cancellationToken);
        var categoriesById = await LoadCategoriesMapAsync(items.Select(i => i.CategoryId), cancellationToken);

        var response = items.Select(item => ToFoodItemResponse(item, categoriesById)).ToArray();
        return ApplicationResult<IReadOnlyList<FoodItemResponse>>.Success(response);
    }

    public async Task<ApplicationResult<FoodItemResponse>> CreateItemAsync(
        Guid userId,
        CreateFoodItemRequest request,
        CancellationToken cancellationToken = default)
    {
        var validated = ValidateFoodItemInput(request.Name, request.Color, request.CategoryId);
        if (!validated.IsSuccess || validated.Value is null)
        {
            return ApplicationResult<FoodItemResponse>.Failure(
                validated.Status,
                validated.Error!.Code,
                validated.Error.Message,
                validated.Error.Field);
        }

        var activeCoupleId = await FindActiveCoupleIdAsync(userId, cancellationToken);
        if (!activeCoupleId.HasValue)
        {
            return ApplicationResult<FoodItemResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.CoupleNotFound,
                "Active couple not found.");
        }

        var coupleId = activeCoupleId.Value;
        var input = validated.Value;

        try
        {
            return await _transactionLockHelper.ExecuteWithCoupleLockAsync(
                coupleId,
                async ct =>
                {
                    _dbContext.ChangeTracker.Clear();

                    var isActiveMember = await _dbContext.CoupleMembers
                        .AsNoTracking()
                        .AnyAsync(m => m.CoupleId == coupleId && m.UserId == userId && m.Status == CoupleMemberStatus.Active, ct);

                    if (!isActiveMember)
                    {
                        return ApplicationResult<FoodItemResponse>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.CoupleDisconnectedReadonly,
                            "Couple is disconnected, cannot perform write mutations.");
                    }

                    FoodCategory? category = null;
                    if (input.CategoryId.HasValue)
                    {
                        var categoryResult = await ValidateActiveCategoryAsync(input.CategoryId.Value, ct);
                        if (!categoryResult.IsSuccess)
                        {
                            return ApplicationResult<FoodItemResponse>.Failure(
                                categoryResult.Status,
                                categoryResult.Error!.Code,
                                categoryResult.Error.Message,
                                categoryResult.Error.Field);
                        }
                        category = categoryResult.Value;
                    }

                    var duplicateExists = await HasDuplicateFoodNameAsync(coupleId, input.Name, excludeFoodItemId: null, ct);
                    if (duplicateExists)
                    {
                        return ApplicationResult<FoodItemResponse>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.FoodItemDuplicateName,
                            "A food item with this name already exists for the couple.",
                            "name");
                    }

                    var now = _timeProvider.GetUtcNow().UtcDateTime;
                    var item = FoodItem.Create(
                        coupleId,
                        input.Name,
                        input.Color,
                        input.CategoryId,
                        userId,
                        now);

                    _dbContext.FoodItems.Add(item);

                    _auditWriter.Stage(
                        userId,
                        "FoodItem.Created",
                        "FoodItem",
                        item.Id,
                        null,
                        JsonSerializer.Serialize(new
                        {
                            item.CoupleId,
                            item.Name,
                            item.Color,
                            item.CategoryId,
                            item.IsActive
                        }),
                        eventId: Guid.NewGuid());

                    await _dbContext.SaveChangesAsync(ct);

                    return ApplicationResult<FoodItemResponse>.Success(
                        ToFoodItemResponse(item, category),
                        ApplicationResultStatus.Created);
                },
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return MapExceptionFailure<FoodItemResponse>(ex);
        }
    }

    public async Task<ApplicationResult<FoodItemResponse>> UpdateItemAsync(
        Guid userId,
        Guid foodItemId,
        UpdateFoodItemRequest request,
        CancellationToken cancellationToken = default)
    {
        var validated = ValidateFoodItemInput(request.Name, request.Color, request.CategoryId);
        if (!validated.IsSuccess || validated.Value is null)
        {
            return ApplicationResult<FoodItemResponse>.Failure(
                validated.Status,
                validated.Error!.Code,
                validated.Error.Message,
                validated.Error.Field);
        }

        var preLookup = await _dbContext.FoodItems
            .AsNoTracking()
            .Where(f => f.Id == foodItemId && !f.IsDeleted)
            .Select(f => new { f.Id, f.CoupleId })
            .FirstOrDefaultAsync(cancellationToken);

        if (preLookup is null)
        {
            return FoodItemNotFoundFailure<FoodItemResponse>();
        }

        var isMember = await _dbContext.CoupleMembers
            .AsNoTracking()
            .AnyAsync(m => m.CoupleId == preLookup.CoupleId && m.UserId == userId, cancellationToken);

        if (!isMember)
        {
            return FoodItemNotFoundFailure<FoodItemResponse>();
        }

        var input = validated.Value;

        try
        {
            return await _transactionLockHelper.ExecuteWithCoupleLockAsync(
                preLookup.CoupleId,
                async ct =>
                {
                    _dbContext.ChangeTracker.Clear();

                    var isActiveMember = await _dbContext.CoupleMembers
                        .AsNoTracking()
                        .AnyAsync(m => m.CoupleId == preLookup.CoupleId && m.UserId == userId && m.Status == CoupleMemberStatus.Active, ct);

                    if (!isActiveMember)
                    {
                        return ApplicationResult<FoodItemResponse>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.CoupleDisconnectedReadonly,
                            "Couple is disconnected, cannot perform write mutations.");
                    }

                    var item = await _dbContext.FoodItems
                        .FirstOrDefaultAsync(f => f.Id == foodItemId && !f.IsDeleted, ct);

                    if (item is null)
                    {
                        return FoodItemNotFoundFailure<FoodItemResponse>();
                    }

                    FoodCategory? category = null;
                    if (input.CategoryId.HasValue)
                    {
                        if (item.CategoryId.HasValue && item.CategoryId.Value == input.CategoryId.Value)
                        {
                            // Allow retaining the existing category even if a Manager later deactivated it.
                            category = await _dbContext.FoodCategories
                                .AsNoTracking()
                                .FirstOrDefaultAsync(c => c.Id == input.CategoryId.Value, ct);
                            if (category is null)
                            {
                                return ApplicationResult<FoodItemResponse>.Failure(
                                    ApplicationResultStatus.UnprocessableEntity,
                                    ErrorCodes.FoodCategoryNotFound,
                                    "Food category was not found.",
                                    "categoryId");
                            }
                        }
                        else
                        {
                            var categoryResult = await ValidateActiveCategoryAsync(input.CategoryId.Value, ct);
                            if (!categoryResult.IsSuccess)
                            {
                                return ApplicationResult<FoodItemResponse>.Failure(
                                    categoryResult.Status,
                                    categoryResult.Error!.Code,
                                    categoryResult.Error.Message,
                                    categoryResult.Error.Field);
                            }
                            category = categoryResult.Value;
                        }
                    }

                    var duplicateExists = await HasDuplicateFoodNameAsync(item.CoupleId, input.Name, excludeFoodItemId: item.Id, ct);
                    if (duplicateExists)
                    {
                        return ApplicationResult<FoodItemResponse>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.FoodItemDuplicateName,
                            "A food item with this name already exists for the couple.",
                            "name");
                    }

                    var oldSnapshot = JsonSerializer.Serialize(new
                    {
                        item.Name,
                        item.Color,
                        item.CategoryId,
                        item.IsActive
                    });

                    var nextIsActive = request.IsActive ?? item.IsActive;
                    var now = _timeProvider.GetUtcNow().UtcDateTime;
                    item.Update(input.Name, input.Color, input.CategoryId, nextIsActive, now);

                    _auditWriter.Stage(
                        userId,
                        "FoodItem.Updated",
                        "FoodItem",
                        item.Id,
                        oldSnapshot,
                        JsonSerializer.Serialize(new
                        {
                            item.Name,
                            item.Color,
                            item.CategoryId,
                            item.IsActive
                        }),
                        eventId: Guid.NewGuid());

                    await _dbContext.SaveChangesAsync(ct);

                    return ApplicationResult<FoodItemResponse>.Success(ToFoodItemResponse(item, category));
                },
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return MapExceptionFailure<FoodItemResponse>(ex);
        }
    }

    public async Task<ApplicationResult<bool>> DeleteItemAsync(
        Guid userId,
        Guid foodItemId,
        CancellationToken cancellationToken = default)
    {
        var preLookup = await _dbContext.FoodItems
            .AsNoTracking()
            .Where(f => f.Id == foodItemId && !f.IsDeleted)
            .Select(f => new { f.Id, f.CoupleId })
            .FirstOrDefaultAsync(cancellationToken);

        if (preLookup is null)
        {
            return FoodItemNotFoundFailure<bool>();
        }

        var isMember = await _dbContext.CoupleMembers
            .AsNoTracking()
            .AnyAsync(m => m.CoupleId == preLookup.CoupleId && m.UserId == userId, cancellationToken);

        if (!isMember)
        {
            return FoodItemNotFoundFailure<bool>();
        }

        try
        {
            return await _transactionLockHelper.ExecuteWithCoupleLockAsync(
                preLookup.CoupleId,
                async ct =>
                {
                    _dbContext.ChangeTracker.Clear();

                    var isActiveMember = await _dbContext.CoupleMembers
                        .AsNoTracking()
                        .AnyAsync(m => m.CoupleId == preLookup.CoupleId && m.UserId == userId && m.Status == CoupleMemberStatus.Active, ct);

                    if (!isActiveMember)
                    {
                        return ApplicationResult<bool>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.CoupleDisconnectedReadonly,
                            "Couple is disconnected, cannot perform write mutations.");
                    }

                    var item = await _dbContext.FoodItems
                        .FirstOrDefaultAsync(f => f.Id == foodItemId && !f.IsDeleted, ct);

                    if (item is null)
                    {
                        return FoodItemNotFoundFailure<bool>();
                    }

                    var now = _timeProvider.GetUtcNow().UtcDateTime;
                    item.SoftDelete(now);

                    _auditWriter.Stage(
                        userId,
                        "FoodItem.Deleted",
                        "FoodItem",
                        item.Id,
                        JsonSerializer.Serialize(new { IsDeleted = false }),
                        JsonSerializer.Serialize(new { IsDeleted = true, UpdatedAt = now }),
                        eventId: Guid.NewGuid());

                    await _dbContext.SaveChangesAsync(ct);

                    return ApplicationResult<bool>.Success(true, ApplicationResultStatus.NoContent);
                },
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return MapExceptionFailure<bool>(ex);
        }
    }

    public async Task<ApplicationResult<FoodRouletteSpinOutcome>> SpinAsync(
        Guid userId,
        string? idempotencyKeyHeader,
        SpinFoodRouletteRequest request,
        string? rawPayloadJson = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKeyHeader))
        {
            return ApplicationResult<FoodRouletteSpinOutcome>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "Idempotency-Key header is required.");
        }

        if (!IdempotencyService.TryParseUuidV4(idempotencyKeyHeader, out var parsedKey))
        {
            return ApplicationResult<FoodRouletteSpinOutcome>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "Idempotency-Key header must be a valid UUID v4.");
        }

        if (request.CategoryId == Guid.Empty)
        {
            return ApplicationResult<FoodRouletteSpinOutcome>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "categoryId cannot be an empty GUID.",
                "categoryId");
        }

        var normalizedNote = NormalizeOptional(request.Note);
        if (normalizedNote is not null && normalizedNote.Length > MaxSpinNoteLength)
        {
            return ApplicationResult<FoodRouletteSpinOutcome>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationMaxLength,
                $"Note cannot exceed {MaxSpinNoteLength} characters.",
                "note");
        }

        var effectivePayloadJson = string.IsNullOrWhiteSpace(rawPayloadJson)
            ? JsonSerializer.Serialize(request, WebJsonOptions)
            : rawPayloadJson;

        var activeCoupleId = await FindActiveCoupleIdAsync(userId, cancellationToken);
        if (!activeCoupleId.HasValue)
        {
            var priorCoupleId = await _dbContext.IdempotencyRecords
                .AsNoTracking()
                .Where(r => r.ActorUserId == userId
                            && r.OperationName == SpinOperationName
                            && r.IdempotencyKey == parsedKey)
                .OrderByDescending(r => r.CreatedAt)
                .Select(r => r.ResourceId)
                .FirstOrDefaultAsync(cancellationToken);

            if (Guid.TryParse(priorCoupleId, out var disconnectedCoupleId))
            {
                var disconnectedCheck = await _idempotencyService.CheckOrReplayAsync(
                    idempotencyKeyHeader,
                    userId,
                    SpinOperationName,
                    disconnectedCoupleId.ToString(),
                    effectivePayloadJson,
                    async ct =>
                    {
                        var guard = await _coupleAccessGuard.CheckAccessAsync(userId, disconnectedCoupleId, CoupleAccessType.Write, ct);
                        return !guard.IsSuccess;
                    },
                    cancellationToken);

                if (disconnectedCheck.ErrorStatus.HasValue)
                {
                    return ApplicationResult<FoodRouletteSpinOutcome>.Failure(
                        disconnectedCheck.ErrorStatus.Value,
                        disconnectedCheck.ErrorCode ?? ErrorCodes.CoupleDisconnectedReadonly,
                        disconnectedCheck.ErrorMessage ?? "Couple is disconnected, cannot perform write mutations.");
                }
            }

            return ApplicationResult<FoodRouletteSpinOutcome>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.CoupleNotFound,
                "Active couple not found.");
        }

        var coupleId = activeCoupleId.Value;

        var preReplay = await _idempotencyService.CheckOrReplayAsync(
            idempotencyKeyHeader,
            userId,
            SpinOperationName,
            coupleId.ToString(),
            effectivePayloadJson,
            async ct =>
            {
                var guard = await _coupleAccessGuard.CheckAccessAsync(userId, coupleId, CoupleAccessType.Write, ct);
                return !guard.IsSuccess;
            },
            cancellationToken);

        if (preReplay.ErrorStatus.HasValue)
        {
            return ApplicationResult<FoodRouletteSpinOutcome>.Failure(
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
            return await _transactionLockHelper.ExecuteWithCoupleLockAsync(
                coupleId,
                async ct =>
                {
                    _dbContext.ChangeTracker.Clear();

                    var isActiveMember = await _dbContext.CoupleMembers
                        .AsNoTracking()
                        .AnyAsync(m => m.CoupleId == coupleId && m.UserId == userId && m.Status == CoupleMemberStatus.Active, ct);

                    if (!isActiveMember)
                    {
                        return ApplicationResult<FoodRouletteSpinOutcome>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.CoupleDisconnectedReadonly,
                            "Couple is disconnected, cannot perform write mutations.");
                    }

                    var lockedReplay = await _idempotencyService.CheckOrReplayAsync(
                        idempotencyKeyHeader,
                        userId,
                        SpinOperationName,
                        coupleId.ToString(),
                        effectivePayloadJson,
                        _ => Task.FromResult(false),
                        ct);

                    if (lockedReplay.ErrorStatus.HasValue)
                    {
                        return ApplicationResult<FoodRouletteSpinOutcome>.Failure(
                            lockedReplay.ErrorStatus.Value,
                            lockedReplay.ErrorCode ?? ErrorCodes.CommonConflict,
                            lockedReplay.ErrorMessage ?? "Idempotency check failed.");
                    }

                    if (lockedReplay.IsReplay)
                    {
                        return BuildReplayOutcome(lockedReplay);
                    }

                    if (request.CategoryId.HasValue)
                    {
                        var categoryResult = await ValidateActiveCategoryAsync(request.CategoryId.Value, ct);
                        if (!categoryResult.IsSuccess)
                        {
                            return ApplicationResult<FoodRouletteSpinOutcome>.Failure(
                                categoryResult.Status,
                                categoryResult.Error!.Code,
                                categoryResult.Error.Message,
                                categoryResult.Error.Field);
                        }
                    }

                    var candidatesQuery = _dbContext.FoodItems
                        .AsNoTracking()
                        .Where(f => f.CoupleId == coupleId && !f.IsDeleted && f.IsActive);

                    if (request.CategoryId.HasValue)
                    {
                        candidatesQuery = candidatesQuery.Where(f => f.CategoryId == request.CategoryId.Value);
                    }

                    var candidates = await candidatesQuery
                        .OrderBy(f => f.CreatedAt)
                        .ThenBy(f => f.Id)
                        .ToListAsync(ct);

                    if (candidates.Count == 0)
                    {
                        return ApplicationResult<FoodRouletteSpinOutcome>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.FoodRouletteEmpty,
                            "No active food item is available to spin.");
                    }

                    var selectedIndex = _randomizer.NextIndex(candidates.Count);
                    if (selectedIndex < 0 || selectedIndex >= candidates.Count)
                    {
                        throw new InvalidOperationException(
                            $"Randomizer returned out-of-range index {selectedIndex} for {candidates.Count} candidates.");
                    }

                    var winner = candidates[selectedIndex];
                    var now = _timeProvider.GetUtcNow().UtcDateTime;

                    var spin = FoodRouletteSpin.Create(
                        coupleId,
                        winner.Id,
                        winner.Name,
                        userId,
                        now,
                        normalizedNote);

                    _dbContext.FoodRouletteSpins.Add(spin);

                    var spunByDisplayName = await _dbContext.UserProfiles
                        .AsNoTracking()
                        .Where(p => p.UserId == userId)
                        .Select(p => p.DisplayName)
                        .FirstOrDefaultAsync(ct);

                    var response = new FoodRouletteSpinResultResponse(
                        spin.Id,
                        spin.CoupleId,
                        spin.SelectedFoodItemId,
                        spin.SelectedFoodItemNameSnapshot,
                        spin.SpunByUserId,
                        spunByDisplayName,
                        NormalizeUtc(spin.ResultAt),
                        spin.Note,
                        new SelectedFoodItemSummary(
                            winner.Id,
                            winner.Name,
                            winner.Color,
                            winner.CategoryId));

                    var responseEnvelopeJson = JsonSerializer.Serialize(
                        ApiResponse<FoodRouletteSpinResultResponse>.Success(response),
                        WebJsonOptions);

                    _idempotencyService.StageSnapshot(
                        idempotencyKeyHeader!,
                        userId,
                        SpinOperationName,
                        coupleId.ToString(),
                        effectivePayloadJson,
                        IdempotencyReplayResult.MapToHttpStatusCode(ApplicationResultStatus.Ok),
                        responseEnvelopeJson);

                    _auditWriter.Stage(
                        userId,
                        "FoodRoulette.Spun",
                        "FoodRouletteSpin",
                        spin.Id,
                        null,
                        JsonSerializer.Serialize(new
                        {
                            spin.CoupleId,
                            spin.SelectedFoodItemId,
                            spin.SelectedFoodItemNameSnapshot,
                            CategoryFilterId = request.CategoryId,
                            spin.Note,
                            spin.ResultAt
                        }),
                        eventId: Guid.NewGuid());

                    await _dbContext.SaveChangesAsync(ct);

                    return ApplicationResult<FoodRouletteSpinOutcome>.Success(
                        new FoodRouletteSpinOutcome(response));
                },
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return MapExceptionFailure<FoodRouletteSpinOutcome>(ex);
        }
    }

    public async Task<ApplicationResult<PagedResult<FoodRouletteSpinHistoryResponse>>> ListSpinsAsync(
        Guid userId,
        FoodRouletteSpinHistoryQuery query,
        CancellationToken cancellationToken = default)
    {
        var pagingError = _pagingOptions.Validate(query.PageNumber, query.PageSize);
        if (pagingError is not null)
        {
            return ApplicationResult<PagedResult<FoodRouletteSpinHistoryResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                pagingError.Code,
                pagingError.Message);
        }

        if (query.CoupleId == Guid.Empty)
        {
            return ApplicationResult<PagedResult<FoodRouletteSpinHistoryResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "coupleId cannot be an empty GUID.",
                "coupleId");
        }

        if (query.SelectedFoodItemId == Guid.Empty)
        {
            return ApplicationResult<PagedResult<FoodRouletteSpinHistoryResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "selectedFoodItemId cannot be an empty GUID.",
                "selectedFoodItemId");
        }

        var sortBy = string.IsNullOrWhiteSpace(query.SortBy) ? "resultAt" : query.SortBy.Trim();
        if (!AllowedSpinSortFields.Contains(sortBy))
        {
            return ApplicationResult<PagedResult<FoodRouletteSpinHistoryResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "sortBy must be one of resultAt, selectedFoodItemNameSnapshot.",
                "sortBy");
        }

        var sortDirection = string.IsNullOrWhiteSpace(query.SortDirection) ? "desc" : query.SortDirection.Trim();
        if (!IsValidSortDirection(sortDirection))
        {
            return ApplicationResult<PagedResult<FoodRouletteSpinHistoryResponse>>.Failure(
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
            return ApplicationResult<PagedResult<FoodRouletteSpinHistoryResponse>>.Failure(
                accessResult.ErrorStatus ?? ApplicationResultStatus.NotFound,
                accessResult.ErrorCode ?? ErrorCodes.CoupleNotFound,
                accessResult.ErrorMessage ?? "Couple not found.");
        }

        var coupleId = accessResult.CoupleId.Value;

        // Query app.FoodRouletteSpins directly without joining/filtering app.FoodItems so
        // renamed or soft-deleted food items never mutate or hide historical spin records.
        IQueryable<FoodRouletteSpin> spinsQuery = _dbContext.FoodRouletteSpins
            .AsNoTracking()
            .Where(s => s.CoupleId == coupleId);

        if (query.SelectedFoodItemId.HasValue)
        {
            spinsQuery = spinsQuery.Where(s => s.SelectedFoodItemId == query.SelectedFoodItemId.Value);
        }

        var searchTerm = NormalizeOptional(query.Search ?? query.Keyword);
        if (searchTerm is not null)
        {
            spinsQuery = spinsQuery.Where(s =>
                s.SelectedFoodItemNameSnapshot.Contains(searchTerm)
                || (s.Note != null && s.Note.Contains(searchTerm)));
        }

        var totalItems = await spinsQuery.CountAsync(cancellationToken);

        var ascending = string.Equals(sortDirection, "asc", StringComparison.OrdinalIgnoreCase);
        spinsQuery = ApplySpinSorting(spinsQuery, sortBy, ascending);

        var pagedSpins = await spinsQuery.ToPagedListAsync(query.PageNumber, query.PageSize, totalItems, cancellationToken);

        var actorIds = pagedSpins.Select(s => s.SpunByUserId).Distinct().ToArray();
        var displayNamesByUserId = actorIds.Length == 0
            ? new Dictionary<Guid, string>()
            : await _dbContext.UserProfiles
                .AsNoTracking()
                .Where(p => actorIds.Contains(p.UserId))
                .ToDictionaryAsync(p => p.UserId, p => p.DisplayName, cancellationToken);

        var items = pagedSpins.Select(spin => new FoodRouletteSpinHistoryResponse(
            spin.Id,
            spin.CoupleId,
            spin.SelectedFoodItemId,
            spin.SelectedFoodItemNameSnapshot,
            spin.SpunByUserId,
            displayNamesByUserId.TryGetValue(spin.SpunByUserId, out var displayName) ? displayName : null,
            NormalizeUtc(spin.ResultAt),
            spin.Note)).ToArray();

        return ApplicationResult<PagedResult<FoodRouletteSpinHistoryResponse>>.Success(
            PagedResult<FoodRouletteSpinHistoryResponse>.Create(items, query.PageNumber, query.PageSize, totalItems));
    }

    private sealed record ValidatedFoodItemInput(
        string Name,
        string? Color,
        Guid? CategoryId);

    private static ApplicationResult<ValidatedFoodItemInput> ValidateFoodItemInput(
        string? name,
        string? color,
        Guid? categoryId)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return ApplicationResult<ValidatedFoodItemInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "Food item name is required.",
                "name");
        }

        var trimmedName = name.Trim();
        if (trimmedName.Length > MaxFoodNameLength)
        {
            return ApplicationResult<ValidatedFoodItemInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationMaxLength,
                $"Food item name cannot exceed {MaxFoodNameLength} characters.",
                "name");
        }

        var normalizedColor = NormalizeOptional(color);
        if (normalizedColor is not null && normalizedColor.Length > MaxFoodColorLength)
        {
            return ApplicationResult<ValidatedFoodItemInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationMaxLength,
                $"Color cannot exceed {MaxFoodColorLength} characters.",
                "color");
        }

        if (categoryId == Guid.Empty)
        {
            return ApplicationResult<ValidatedFoodItemInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "categoryId cannot be an empty GUID.",
                "categoryId");
        }

        return ApplicationResult<ValidatedFoodItemInput>.Success(
            new ValidatedFoodItemInput(trimmedName, normalizedColor, categoryId));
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

    private async Task<ApplicationResult<FoodCategory>> ValidateActiveCategoryAsync(
        Guid categoryId,
        CancellationToken cancellationToken)
    {
        var category = await _dbContext.FoodCategories
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == categoryId, cancellationToken);

        if (category is null)
        {
            return ApplicationResult<FoodCategory>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.FoodCategoryNotFound,
                "Food category was not found.",
                "categoryId");
        }

        if (!category.IsActive)
        {
            return ApplicationResult<FoodCategory>.Failure(
                ApplicationResultStatus.UnprocessableEntity,
                ErrorCodes.FoodCategoryInactive,
                "Food category is inactive.",
                "categoryId");
        }

        return ApplicationResult<FoodCategory>.Success(category);
    }

    private async Task<bool> HasDuplicateFoodNameAsync(
        Guid coupleId,
        string trimmedName,
        Guid? excludeFoodItemId,
        CancellationToken cancellationToken)
    {
        var lowerName = trimmedName.ToLowerInvariant();
        if (_dbContext.Database.IsSqlServer())
        {
            // Query the persisted BIN2-trimmed SQL computed column directly so duplicate checks,
            // UX_FoodItems_Couple_Name, and .NET string.Trim() share identical whitespace rules.
            return await _dbContext.FoodItems
                .AsNoTracking()
                .AnyAsync(f =>
                    f.CoupleId == coupleId
                    && !f.IsDeleted
                    && (!excludeFoodItemId.HasValue || f.Id != excludeFoodItemId.Value)
                    && EF.Property<string?>(f, "NormalizedName") == lowerName,
                    cancellationToken);
        }

        return await _dbContext.FoodItems
            .AsNoTracking()
            .AnyAsync(f =>
                f.CoupleId == coupleId
                && !f.IsDeleted
                && (!excludeFoodItemId.HasValue || f.Id != excludeFoodItemId.Value)
                && f.Name.Trim().ToLowerInvariant() == lowerName,
                cancellationToken);
    }

    private async Task<Dictionary<Guid, FoodCategory>> LoadCategoriesMapAsync(
        IEnumerable<Guid?> categoryIds,
        CancellationToken cancellationToken)
    {
        var ids = categoryIds
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
            .Distinct()
            .ToArray();

        if (ids.Length == 0)
        {
            return new Dictionary<Guid, FoodCategory>();
        }

        return await _dbContext.FoodCategories
            .AsNoTracking()
            .Where(c => ids.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, cancellationToken);
    }

    private static ApplicationResult<FoodRouletteSpinOutcome> BuildReplayOutcome(IdempotencyReplayResult replay)
    {
        var envelope = string.IsNullOrWhiteSpace(replay.ResponseBodyJson)
            ? null
            : JsonSerializer.Deserialize<ApiResponse<FoodRouletteSpinResultResponse>>(replay.ResponseBodyJson, WebJsonOptions);

        if (envelope?.Data is null)
        {
            return ApplicationResult<FoodRouletteSpinOutcome>.Failure(
                ApplicationResultStatus.InternalServerError,
                ErrorCodes.CommonUnexpectedError,
                "Stored idempotency snapshot could not be read.");
        }

        var normalizedData = envelope.Data with
        {
            ResultAt = NormalizeUtc(envelope.Data.ResultAt)
        };

        return ApplicationResult<FoodRouletteSpinOutcome>.Success(
            new FoodRouletteSpinOutcome(
                normalizedData,
                IsIdempotentReplay: true,
                ReplayStatusCode: replay.StatusCode,
                ReplayBodyJson: replay.ResponseBodyJson));
    }

    private ApplicationResult<T> MapExceptionFailure<T>(Exception ex)
    {
        var status = _dbExceptionMapper.GetStatusCode(ex);
        var error = _dbExceptionMapper.Map(ex, ErrorCodes.FoodItemConcurrencyConflict);

        if (status == ApplicationResultStatus.InternalServerError)
        {
            _logger.LogError(ex, "Unexpected error in {ServiceName}.", nameof(FoodService));
        }

        return ApplicationResult<T>.Failure(status, error.Code, error.Message, error.Field);
    }

    private static ApplicationResult<T> FoodItemNotFoundFailure<T>()
    {
        return ApplicationResult<T>.Failure(
            ApplicationResultStatus.NotFound,
            ErrorCodes.FoodItemNotFound,
            "Food item was not found.");
    }

    private static IQueryable<FoodItem> ApplyFoodItemSorting(IQueryable<FoodItem> query, string sortBy, bool ascending)
    {
        return sortBy.ToLowerInvariant() switch
        {
            "name" => ascending
                ? query.OrderBy(f => f.Name).ThenBy(f => f.Id)
                : query.OrderByDescending(f => f.Name).ThenByDescending(f => f.Id),
            "updatedat" => ascending
                ? query.OrderBy(f => f.UpdatedAt ?? f.CreatedAt).ThenBy(f => f.Id)
                : query.OrderByDescending(f => f.UpdatedAt ?? f.CreatedAt).ThenByDescending(f => f.Id),
            "isactive" => ascending
                ? query.OrderBy(f => f.IsActive).ThenBy(f => f.CreatedAt).ThenBy(f => f.Id)
                : query.OrderByDescending(f => f.IsActive).ThenByDescending(f => f.CreatedAt).ThenByDescending(f => f.Id),
            _ => ascending
                ? query.OrderBy(f => f.CreatedAt).ThenBy(f => f.Id)
                : query.OrderByDescending(f => f.CreatedAt).ThenByDescending(f => f.Id)
        };
    }

    private static IQueryable<FoodRouletteSpin> ApplySpinSorting(IQueryable<FoodRouletteSpin> query, string sortBy, bool ascending)
    {
        return sortBy.ToLowerInvariant() switch
        {
            "selectedfooditemnamesnapshot" => ascending
                ? query.OrderBy(s => s.SelectedFoodItemNameSnapshot).ThenByDescending(s => s.ResultAt).ThenBy(s => s.Id)
                : query.OrderByDescending(s => s.SelectedFoodItemNameSnapshot).ThenByDescending(s => s.ResultAt).ThenByDescending(s => s.Id),
            _ => ascending
                ? query.OrderBy(s => s.ResultAt).ThenBy(s => s.Id)
                : query.OrderByDescending(s => s.ResultAt).ThenByDescending(s => s.Id)
        };
    }

    private static FoodItemResponse ToFoodItemResponse(
        FoodItem item,
        IReadOnlyDictionary<Guid, FoodCategory> categoriesById)
    {
        FoodCategory? category = null;
        if (item.CategoryId.HasValue)
        {
            categoriesById.TryGetValue(item.CategoryId.Value, out category);
        }

        return ToFoodItemResponse(item, category);
    }

    private static FoodItemResponse ToFoodItemResponse(FoodItem item, FoodCategory? category)
    {
        return new FoodItemResponse(
            item.Id,
            item.CoupleId,
            item.Name,
            item.Color,
            item.CategoryId,
            category?.Code,
            category?.Name,
            item.CreatedByUserId,
            item.IsActive,
            NormalizeUtc(item.CreatedAt),
            NormalizeUtc(item.UpdatedAt));
    }

    private static DateTime NormalizeUtc(DateTime value) => UtcDateTimeHelper.NormalizeUtc(value);

    private static DateTime? NormalizeUtc(DateTime? value) => UtcDateTimeHelper.NormalizeUtc(value);

    private static bool IsValidSortDirection(string sortDirection)
    {
        return string.Equals(sortDirection, "asc", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sortDirection, "desc", StringComparison.OrdinalIgnoreCase);
    }

    private static string? NormalizeOptional(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
