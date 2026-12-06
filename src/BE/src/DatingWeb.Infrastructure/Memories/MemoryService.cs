using System.Text.Json;
using DatingWeb.Application.Common;
using DatingWeb.Application.Files;
using DatingWeb.Application.Memories;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Memories;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DatingWeb.Infrastructure.Memories;

public sealed class MemoryService : IMemoryService
{
    private const int MaxTitleLength = 200;
    private const int MaxLocationNameLength = 250;
    private const int MaxDescriptionLength = 2000;
    private const decimal MinLatitude = -90m;
    private const decimal MaxLatitude = 90m;
    private const decimal MinLongitude = -180m;
    private const decimal MaxLongitude = 180m;

    private static readonly HashSet<string> AllowedSortFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "memoryDate",
        "createdAt",
        "title",
        "updatedAt"
    };

    private readonly DatingWebDbContext _dbContext;
    private readonly ICoupleAccessGuard _coupleAccessGuard;
    private readonly ITransactionLockHelper _transactionLockHelper;
    private readonly IFileContentStore _fileContentStore;
    private readonly IAuditWriter _auditWriter;
    private readonly IDbExceptionMapper _dbExceptionMapper;
    private readonly PagingOptions _pagingOptions;
    private readonly FileStorageOptions _fileStorageOptions;
    private readonly TimeProvider _timeProvider;
    private readonly IAppSettingReader? _appSettingReader;

    public MemoryService(
        DatingWebDbContext dbContext,
        ICoupleAccessGuard coupleAccessGuard,
        ITransactionLockHelper transactionLockHelper,
        IFileContentStore fileContentStore,
        IAuditWriter auditWriter,
        IDbExceptionMapper dbExceptionMapper,
        PagingOptions pagingOptions,
        IOptions<FileStorageOptions> fileStorageOptions,
        TimeProvider timeProvider,
        IAppSettingReader? appSettingReader = null)
    {
        _dbContext = dbContext;
        _coupleAccessGuard = coupleAccessGuard;
        _transactionLockHelper = transactionLockHelper;
        _fileContentStore = fileContentStore;
        _auditWriter = auditWriter;
        _dbExceptionMapper = dbExceptionMapper;
        _pagingOptions = pagingOptions;
        _fileStorageOptions = fileStorageOptions.Value;
        _timeProvider = timeProvider;
        _appSettingReader = appSettingReader;
    }

    public async Task<ApplicationResult<PagedResult<MemorySummaryResponse>>> ListAsync(
        Guid userId,
        MemoryQuery query,
        CancellationToken cancellationToken = default)
    {
        var pagingError = _pagingOptions.Validate(query.PageNumber, query.PageSize);
        if (pagingError is not null)
        {
            return ApplicationResult<PagedResult<MemorySummaryResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                pagingError.Code,
                pagingError.Message);
        }

        MemoryType? typeFilter = null;
        if (!string.IsNullOrWhiteSpace(query.Type))
        {
            if (!TryParseMemoryType(query.Type, out var parsedType))
            {
                return ApplicationResult<PagedResult<MemorySummaryResponse>>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.ValidationInvalidFormat,
                    "Memory type must be Visited or Wishlist.",
                    "type");
            }
            typeFilter = parsedType;
        }

        MemoryVisibility? visibilityFilter = null;
        if (!string.IsNullOrWhiteSpace(query.Visibility))
        {
            if (!TryParseVisibility(query.Visibility, out var parsedVisibility, out var visibilityStatus, out var visibilityCode, out var visibilityMsg))
            {
                return ApplicationResult<PagedResult<MemorySummaryResponse>>.Failure(
                    visibilityStatus,
                    visibilityCode,
                    visibilityMsg,
                    "visibility");
            }
            visibilityFilter = parsedVisibility;
        }

        if (query.FromDate.HasValue && query.ToDate.HasValue && query.FromDate.Value > query.ToDate.Value)
        {
            return ApplicationResult<PagedResult<MemorySummaryResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationOutOfRange,
                "fromDate cannot be later than toDate.",
                "fromDate");
        }

        var sortBy = string.IsNullOrWhiteSpace(query.SortBy) ? "memoryDate" : query.SortBy.Trim();
        if (!AllowedSortFields.Contains(sortBy))
        {
            return ApplicationResult<PagedResult<MemorySummaryResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "sortBy must be one of memoryDate, createdAt, title, updatedAt.",
                "sortBy");
        }

        var sortDirection = string.IsNullOrWhiteSpace(query.SortDirection) ? "desc" : query.SortDirection.Trim();
        if (!string.Equals(sortDirection, "asc", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(sortDirection, "desc", StringComparison.OrdinalIgnoreCase))
        {
            return ApplicationResult<PagedResult<MemorySummaryResponse>>.Failure(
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
            return ApplicationResult<PagedResult<MemorySummaryResponse>>.Failure(
                accessResult.ErrorStatus ?? ApplicationResultStatus.NotFound,
                accessResult.ErrorCode ?? ErrorCodes.CoupleNotFound,
                accessResult.ErrorMessage ?? "Couple not found.");
        }

        var coupleId = accessResult.CoupleId.Value;

        IQueryable<Memory> memoriesQuery = _dbContext.Memories
            .AsNoTracking()
            .Where(m => m.CoupleId == coupleId
                && !m.IsDeleted
                && m.Status == MemoryStatus.Active
                && (m.Visibility == MemoryVisibility.CoupleOnly
                    || (m.Visibility == MemoryVisibility.Private && m.CreatedByUserId == userId)));

        if (typeFilter.HasValue)
        {
            memoriesQuery = memoriesQuery.Where(m => m.Type == typeFilter.Value);
        }

        if (query.IsFavorite.HasValue)
        {
            memoriesQuery = memoriesQuery.Where(m => m.IsFavorite == query.IsFavorite.Value);
        }

        if (visibilityFilter.HasValue)
        {
            memoriesQuery = memoriesQuery.Where(m => m.Visibility == visibilityFilter.Value);
        }

        if (query.FromDate.HasValue)
        {
            memoriesQuery = memoriesQuery.Where(m => m.MemoryDate >= query.FromDate.Value);
        }

        if (query.ToDate.HasValue)
        {
            memoriesQuery = memoriesQuery.Where(m => m.MemoryDate <= query.ToDate.Value);
        }

        var searchTerm = NormalizeOptional(query.Search ?? query.Keyword);
        if (searchTerm is not null)
        {
            memoriesQuery = memoriesQuery.Where(m =>
                m.Title.Contains(searchTerm)
                || (m.LocationName != null && m.LocationName.Contains(searchTerm))
                || (m.Description != null && m.Description.Contains(searchTerm)));
        }

        var totalItems = await memoriesQuery.CountAsync(cancellationToken);

        var ascending = string.Equals(sortDirection, "asc", StringComparison.OrdinalIgnoreCase);
        memoriesQuery = ApplySorting(memoriesQuery, sortBy, ascending);

        var pagedMemories = await memoriesQuery.ToPagedListAsync(query.PageNumber, query.PageSize, totalItems, cancellationToken);

        var imagesByMemory = await LoadImagesForMemoriesAsync(
            pagedMemories.Select(m => m.Id).ToArray(),
            cancellationToken);

        var items = pagedMemories.Select(m =>
        {
            var images = imagesByMemory.TryGetValue(m.Id, out var list) ? list : Array.Empty<MemoryImageResponse>();
            return new MemorySummaryResponse(
                m.Id,
                m.CoupleId,
                m.Title,
                m.LocationName,
                m.Latitude,
                m.Longitude,
                m.MemoryDate,
                m.Type.ToString(),
                m.Description,
                m.IsFavorite,
                m.Visibility.ToString(),
                m.Status.ToString(),
                m.CreatedByUserId,
                m.UpdatedByUserId,
                UtcDateTimeHelper.NormalizeUtc(m.CreatedAt),
                UtcDateTimeHelper.NormalizeUtc(m.UpdatedAt),
                images.Count,
                images.Count > 0 ? images[0].ContentUrl : null,
                images);
        }).ToArray();

        return ApplicationResult<PagedResult<MemorySummaryResponse>>.Success(
            PagedResult<MemorySummaryResponse>.Create(items, query.PageNumber, query.PageSize, totalItems));
    }

    public async Task<ApplicationResult<MemoryDetailResponse>> GetByIdAsync(
        Guid userId,
        Guid memoryId,
        CancellationToken cancellationToken = default)
    {
        var memory = await _dbContext.Memories
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == memoryId && !m.IsDeleted && m.Status == MemoryStatus.Active, cancellationToken);

        if (memory is null)
        {
            return MemoryNotFoundFailure<MemoryDetailResponse>();
        }

        var accessResult = await _coupleAccessGuard.CheckAccessAsync(
            userId,
            memory.CoupleId,
            CoupleAccessType.Read,
            cancellationToken);

        if (!accessResult.IsSuccess)
        {
            return MemoryNotFoundFailure<MemoryDetailResponse>();
        }

        if (!IsVisibleToUser(memory, userId))
        {
            return MemoryNotFoundFailure<MemoryDetailResponse>();
        }

        var imagesByMemory = await LoadImagesForMemoriesAsync([memory.Id], cancellationToken);
        var images = imagesByMemory.TryGetValue(memory.Id, out var list) ? list : Array.Empty<MemoryImageResponse>();

        return ApplicationResult<MemoryDetailResponse>.Success(ToDetailResponse(memory, images));
    }

    public async Task<ApplicationResult<MemoryDetailResponse>> CreateAsync(
        Guid userId,
        CreateMemoryRequest request,
        CancellationToken cancellationToken = default)
    {
        var maxImagesPerMemory = _appSettingReader is not null
            ? await _appSettingReader.GetIntAsync(
                AppSettingKeys.MemoryMaxImagesPerMemory,
                _fileStorageOptions.MaxImagesPerMemory,
                min: 1,
                max: 50,
                cancellationToken: cancellationToken)
            : _fileStorageOptions.MaxImagesPerMemory;

        var validated = ValidateCreateOrUpdateInput(
            request.Title,
            request.LocationName,
            request.Latitude,
            request.Longitude,
            request.MemoryDate,
            request.Type,
            request.Note,
            request.Description,
            request.Visibility,
            request.FileIds,
            maxImagesPerMemory);

        if (!validated.IsSuccess || validated.Value is null)
        {
            return ApplicationResult<MemoryDetailResponse>.Failure(
                validated.Status,
                validated.Error!.Code,
                validated.Error.Message,
                validated.Error.Field);
        }

        var activeLookup = await _dbContext.CoupleMembers
            .AsNoTracking()
            .Where(m => m.UserId == userId && m.Status == CoupleMemberStatus.Active)
            .Select(m => new { m.CoupleId })
            .FirstOrDefaultAsync(cancellationToken);

        if (activeLookup is null)
        {
            return ApplicationResult<MemoryDetailResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.CoupleNotFound,
                "Active couple not found.");
        }

        var coupleId = activeLookup.CoupleId;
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
                        return ApplicationResult<MemoryDetailResponse>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.CommonConflict,
                            "Active couple membership changed during lock acquisition.");
                    }

                    var attachmentResult = await ValidateAndLoadNewAttachmentsAsync(
                        input.FileIds ?? Array.Empty<Guid>(),
                        userId,
                        coupleId,
                        ct);

                    if (!attachmentResult.IsSuccess || attachmentResult.Value is null)
                    {
                        return ApplicationResult<MemoryDetailResponse>.Failure(
                            attachmentResult.Status,
                            attachmentResult.Error!.Code,
                            attachmentResult.Error.Message,
                            attachmentResult.Error.Field);
                    }

                    var now = _timeProvider.GetUtcNow().UtcDateTime;
                    var memory = Memory.Create(
                        coupleId,
                        input.Title,
                        input.LocationName,
                        input.Latitude,
                        input.Longitude,
                        input.MemoryDate,
                        input.Type,
                        input.Description,
                        input.Visibility,
                        userId,
                        now);

                    _dbContext.Memories.Add(memory);

                    var attachedFiles = attachmentResult.Value;
                    var createdImages = new List<MemoryImageResponse>(attachedFiles.Count);
                    for (var i = 0; i < attachedFiles.Count; i++)
                    {
                        var file = attachedFiles[i];
                        var memoryImage = MemoryImage.Create(memory.Id, file.Id, i, null, now);
                        _dbContext.MemoryImages.Add(memoryImage);
                        file.MarkBound(coupleId, memory.Id);
                        createdImages.Add(ToImageResponse(memoryImage.Id, file, i, null));
                    }

                    _auditWriter.Stage(
                        userId,
                        "Memory.Created",
                        "Memory",
                        memory.Id,
                        null,
                        SerializeAuditSnapshot(memory, attachedFiles.Select(f => f.Id).ToArray()),
                        eventId: Guid.NewGuid());

                    await _dbContext.SaveChangesAsync(ct);

                    return ApplicationResult<MemoryDetailResponse>.Success(
                        ToDetailResponse(memory, createdImages),
                        ApplicationResultStatus.Created);
                },
                cancellationToken);
        }
        catch (Exception ex)
        {
            return MapExceptionFailure<MemoryDetailResponse>(ex);
        }
    }

    public async Task<ApplicationResult<MemoryDetailResponse>> UpdateAsync(
        Guid userId,
        Guid memoryId,
        UpdateMemoryRequest request,
        CancellationToken cancellationToken = default)
    {
        var maxImagesPerMemory = _appSettingReader is not null
            ? await _appSettingReader.GetIntAsync(
                AppSettingKeys.MemoryMaxImagesPerMemory,
                _fileStorageOptions.MaxImagesPerMemory,
                min: 1,
                max: 50,
                cancellationToken: cancellationToken)
            : _fileStorageOptions.MaxImagesPerMemory;

        var validated = ValidateCreateOrUpdateInput(
            request.Title,
            request.LocationName,
            request.Latitude,
            request.Longitude,
            request.MemoryDate,
            request.Type,
            request.Note,
            request.Description,
            request.Visibility,
            request.FileIds,
            maxImagesPerMemory);

        if (!validated.IsSuccess || validated.Value is null)
        {
            return ApplicationResult<MemoryDetailResponse>.Failure(
                validated.Status,
                validated.Error!.Code,
                validated.Error.Message,
                validated.Error.Field);
        }

        var preLookup = await _dbContext.Memories
            .AsNoTracking()
            .Where(m => m.Id == memoryId && !m.IsDeleted && m.Status == MemoryStatus.Active)
            .Select(m => new { m.Id, m.CoupleId, m.Visibility, m.CreatedByUserId })
            .FirstOrDefaultAsync(cancellationToken);

        if (preLookup is null)
        {
            return MemoryNotFoundFailure<MemoryDetailResponse>();
        }

        var isMember = await _dbContext.CoupleMembers
            .AsNoTracking()
            .AnyAsync(m => m.CoupleId == preLookup.CoupleId && m.UserId == userId, cancellationToken);

        if (!isMember)
        {
            return MemoryNotFoundFailure<MemoryDetailResponse>();
        }

        if (preLookup.Visibility == MemoryVisibility.Private && preLookup.CreatedByUserId != userId)
        {
            return MemoryNotFoundFailure<MemoryDetailResponse>();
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
                        return ApplicationResult<MemoryDetailResponse>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.CoupleDisconnectedReadonly,
                            "Couple is disconnected, cannot perform write mutations.");
                    }

                    var memory = await _dbContext.Memories
                        .FirstOrDefaultAsync(m => m.Id == memoryId && !m.IsDeleted && m.Status == MemoryStatus.Active, ct);

                    if (memory is null || !IsVisibleToUser(memory, userId))
                    {
                        return MemoryNotFoundFailure<MemoryDetailResponse>();
                    }

                    var effectiveVisibility = request.Visibility is null
                        ? memory.Visibility
                        : input.Visibility;

                    if (memory.CreatedByUserId != userId)
                    {
                        var setting = await _dbContext.CoupleSettings
                            .AsNoTracking()
                            .FirstOrDefaultAsync(s => s.CoupleId == memory.CoupleId, ct);

                        if (setting is not null && !setting.AllowPartnerEditMemory)
                        {
                            return ApplicationResult<MemoryDetailResponse>.Failure(
                                ApplicationResultStatus.Forbidden,
                                ErrorCodes.CommonForbidden,
                                "Partner editing of memories is disabled by couple settings.");
                        }

                        if (effectiveVisibility == MemoryVisibility.Private && memory.Visibility != MemoryVisibility.Private)
                        {
                            return ApplicationResult<MemoryDetailResponse>.Failure(
                                ApplicationResultStatus.Forbidden,
                                ErrorCodes.CommonForbidden,
                                "Only the memory creator can set visibility to Private.");
                        }
                    }

                    var existingMemoryImages = await _dbContext.MemoryImages
                        .Where(mi => mi.MemoryId == memory.Id)
                        .OrderBy(mi => mi.SortOrder)
                        .ToListAsync(ct);

                    var oldFileIds = existingMemoryImages.Select(mi => mi.FileId).ToArray();
                    var oldSnapshot = SerializeAuditSnapshot(memory, oldFileIds);
                    var now = _timeProvider.GetUtcNow().UtcDateTime;

                    if (input.FileIds is not null)
                    {
                        var existingByFileId = existingMemoryImages.ToDictionary(mi => mi.FileId);
                        var requestedSet = input.FileIds.ToHashSet();

                        // Remove unlinked MemoryImages (do NOT hard-delete physical files or clear BoundCoupleId)
                        foreach (var existing in existingMemoryImages)
                        {
                            if (!requestedSet.Contains(existing.FileId))
                            {
                                _dbContext.MemoryImages.Remove(existing);
                            }
                        }

                        var newFileIds = input.FileIds.Where(id => !existingByFileId.ContainsKey(id)).ToArray();
                        var newFilesResult = await ValidateAndLoadNewAttachmentsAsync(newFileIds, userId, memory.CoupleId, ct);
                        if (!newFilesResult.IsSuccess || newFilesResult.Value is null)
                        {
                            return ApplicationResult<MemoryDetailResponse>.Failure(
                                newFilesResult.Status,
                                newFilesResult.Error!.Code,
                                newFilesResult.Error.Message,
                                newFilesResult.Error.Field);
                        }

                        var newFilesById = newFilesResult.Value.ToDictionary(f => f.Id);

                        for (var i = 0; i < input.FileIds.Count; i++)
                        {
                            var fileId = input.FileIds[i];
                            if (existingByFileId.TryGetValue(fileId, out var existingImage))
                            {
                                existingImage.UpdateSortOrder(i);
                            }
                            else
                            {
                                var file = newFilesById[fileId];
                                var memoryImage = MemoryImage.Create(memory.Id, file.Id, i, null, now);
                                _dbContext.MemoryImages.Add(memoryImage);
                                file.MarkBound(memory.CoupleId, memory.Id);
                            }
                        }
                    }

                    memory.Update(
                        input.Title,
                        input.LocationName,
                        input.Latitude,
                        input.Longitude,
                        input.MemoryDate,
                        input.Type,
                        input.Description,
                        effectiveVisibility,
                        userId,
                        now);

                    var updatedFileIds = input.FileIds?.ToArray() ?? oldFileIds;
                    _auditWriter.Stage(
                        userId,
                        "Memory.Updated",
                        "Memory",
                        memory.Id,
                        oldSnapshot,
                        SerializeAuditSnapshot(memory, updatedFileIds),
                        eventId: Guid.NewGuid());

                    await _dbContext.SaveChangesAsync(ct);

                    var persistedImages = await LoadImagesForMemoriesAsync([memory.Id], ct);
                    var detailImages = persistedImages.TryGetValue(memory.Id, out var list)
                        ? list
                        : Array.Empty<MemoryImageResponse>();

                    return ApplicationResult<MemoryDetailResponse>.Success(ToDetailResponse(memory, detailImages));
                },
                cancellationToken);
        }
        catch (Exception ex)
        {
            return MapExceptionFailure<MemoryDetailResponse>(ex);
        }
    }

    public async Task<ApplicationResult<bool>> DeleteAsync(
        Guid userId,
        Guid memoryId,
        CancellationToken cancellationToken = default)
    {
        var preLookup = await _dbContext.Memories
            .AsNoTracking()
            .Where(m => m.Id == memoryId && !m.IsDeleted && m.Status == MemoryStatus.Active)
            .Select(m => new { m.Id, m.CoupleId, m.Visibility, m.CreatedByUserId })
            .FirstOrDefaultAsync(cancellationToken);

        if (preLookup is null)
        {
            return MemoryNotFoundFailure<bool>();
        }

        var isMember = await _dbContext.CoupleMembers
            .AsNoTracking()
            .AnyAsync(m => m.CoupleId == preLookup.CoupleId && m.UserId == userId, cancellationToken);

        if (!isMember)
        {
            return MemoryNotFoundFailure<bool>();
        }

        if (preLookup.Visibility == MemoryVisibility.Private && preLookup.CreatedByUserId != userId)
        {
            return MemoryNotFoundFailure<bool>();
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

                    var memory = await _dbContext.Memories
                        .FirstOrDefaultAsync(m => m.Id == memoryId && !m.IsDeleted && m.Status == MemoryStatus.Active, ct);

                    if (memory is null || !IsVisibleToUser(memory, userId))
                    {
                        return MemoryNotFoundFailure<bool>();
                    }

                    if (memory.CreatedByUserId != userId)
                    {
                        var setting = await _dbContext.CoupleSettings
                            .AsNoTracking()
                            .FirstOrDefaultAsync(s => s.CoupleId == memory.CoupleId, ct);

                        if (setting is not null && !setting.AllowPartnerEditMemory)
                        {
                            return ApplicationResult<bool>.Failure(
                                ApplicationResultStatus.Forbidden,
                                ErrorCodes.CommonForbidden,
                                "Partner editing of memories is disabled by couple settings.");
                        }
                    }

                    var now = _timeProvider.GetUtcNow().UtcDateTime;
                    memory.SoftDelete(userId, now);

                    _auditWriter.Stage(
                        userId,
                        "Memory.Deleted",
                        "Memory",
                        memory.Id,
                        JsonSerializer.Serialize(new { IsDeleted = false }),
                        JsonSerializer.Serialize(new { IsDeleted = true, DeletedAt = now }),
                        eventId: Guid.NewGuid());

                    await _dbContext.SaveChangesAsync(ct);

                    return ApplicationResult<bool>.Success(true, ApplicationResultStatus.NoContent);
                },
                cancellationToken);
        }
        catch (Exception ex)
        {
            return MapExceptionFailure<bool>(ex);
        }
    }

    public async Task<ApplicationResult<MemoryDetailResponse>> ToggleFavoriteAsync(
        Guid userId,
        Guid memoryId,
        FavoriteMemoryRequest? request,
        CancellationToken cancellationToken = default)
    {
        var preLookup = await _dbContext.Memories
            .AsNoTracking()
            .Where(m => m.Id == memoryId && !m.IsDeleted && m.Status == MemoryStatus.Active)
            .Select(m => new { m.Id, m.CoupleId, m.Visibility, m.CreatedByUserId })
            .FirstOrDefaultAsync(cancellationToken);

        if (preLookup is null)
        {
            return MemoryNotFoundFailure<MemoryDetailResponse>();
        }

        var isMember = await _dbContext.CoupleMembers
            .AsNoTracking()
            .AnyAsync(m => m.CoupleId == preLookup.CoupleId && m.UserId == userId, cancellationToken);

        if (!isMember)
        {
            return MemoryNotFoundFailure<MemoryDetailResponse>();
        }

        if (preLookup.Visibility == MemoryVisibility.Private && preLookup.CreatedByUserId != userId)
        {
            return MemoryNotFoundFailure<MemoryDetailResponse>();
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
                        return ApplicationResult<MemoryDetailResponse>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.CoupleDisconnectedReadonly,
                            "Couple is disconnected, cannot perform write mutations.");
                    }

                    var memory = await _dbContext.Memories
                        .FirstOrDefaultAsync(m => m.Id == memoryId && !m.IsDeleted && m.Status == MemoryStatus.Active, ct);

                    if (memory is null || !IsVisibleToUser(memory, userId))
                    {
                        return MemoryNotFoundFailure<MemoryDetailResponse>();
                    }

                    var oldFavorite = memory.IsFavorite;
                    var nextFavorite = request?.IsFavorite ?? !oldFavorite;
                    var now = _timeProvider.GetUtcNow().UtcDateTime;

                    memory.SetFavorite(nextFavorite, userId, now);

                    _auditWriter.Stage(
                        userId,
                        "Memory.FavoriteToggled",
                        "Memory",
                        memory.Id,
                        JsonSerializer.Serialize(new { IsFavorite = oldFavorite }),
                        JsonSerializer.Serialize(new { IsFavorite = nextFavorite }),
                        eventId: Guid.NewGuid());

                    await _dbContext.SaveChangesAsync(ct);

                    var persistedImages = await LoadImagesForMemoriesAsync([memory.Id], ct);
                    var detailImages = persistedImages.TryGetValue(memory.Id, out var list)
                        ? list
                        : Array.Empty<MemoryImageResponse>();

                    return ApplicationResult<MemoryDetailResponse>.Success(ToDetailResponse(memory, detailImages));
                },
                cancellationToken);
        }
        catch (Exception ex)
        {
            return MapExceptionFailure<MemoryDetailResponse>(ex);
        }
    }

    private sealed record ValidatedMemoryInput(
        string Title,
        string? LocationName,
        decimal? Latitude,
        decimal? Longitude,
        DateOnly MemoryDate,
        MemoryType Type,
        string? Description,
        MemoryVisibility Visibility,
        IReadOnlyList<Guid>? FileIds);

    private ApplicationResult<ValidatedMemoryInput> ValidateCreateOrUpdateInput(
        string? title,
        string? locationName,
        decimal? latitude,
        decimal? longitude,
        DateOnly? memoryDate,
        string? type,
        string? note,
        string? description,
        string? visibility,
        IReadOnlyList<Guid>? fileIds,
        int maxImagesPerMemory)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return ApplicationResult<ValidatedMemoryInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "Title is required.",
                "title");
        }

        var trimmedTitle = title.Trim();
        if (trimmedTitle.Length > MaxTitleLength)
        {
            return ApplicationResult<ValidatedMemoryInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationMaxLength,
                $"Title cannot exceed {MaxTitleLength} characters.",
                "title");
        }

        var normalizedLocationName = NormalizeOptional(locationName);
        if (normalizedLocationName is not null && normalizedLocationName.Length > MaxLocationNameLength)
        {
            return ApplicationResult<ValidatedMemoryInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationMaxLength,
                $"Location name cannot exceed {MaxLocationNameLength} characters.",
                "locationName");
        }

        if (latitude.HasValue != longitude.HasValue)
        {
            return ApplicationResult<ValidatedMemoryInput>.Failure(
                ApplicationResultStatus.UnprocessableEntity,
                ErrorCodes.MemoryCoordinateInvalid,
                "Latitude and longitude must both be provided or both be null.",
                "latitude");
        }

        if (latitude.HasValue && (latitude.Value < MinLatitude || latitude.Value > MaxLatitude))
        {
            return ApplicationResult<ValidatedMemoryInput>.Failure(
                ApplicationResultStatus.UnprocessableEntity,
                ErrorCodes.MemoryCoordinateInvalid,
                "Latitude must be between -90 and 90.",
                "latitude");
        }

        if (longitude.HasValue && (longitude.Value < MinLongitude || longitude.Value > MaxLongitude))
        {
            return ApplicationResult<ValidatedMemoryInput>.Failure(
                ApplicationResultStatus.UnprocessableEntity,
                ErrorCodes.MemoryCoordinateInvalid,
                "Longitude must be between -180 and 180.",
                "longitude");
        }

        if (!memoryDate.HasValue || memoryDate.Value == default)
        {
            return ApplicationResult<ValidatedMemoryInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "Memory date is required.",
                "memoryDate");
        }

        if (string.IsNullOrWhiteSpace(type))
        {
            return ApplicationResult<ValidatedMemoryInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "Memory type is required.",
                "type");
        }

        if (!TryParseMemoryType(type, out var parsedType))
        {
            return ApplicationResult<ValidatedMemoryInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "Memory type must be Visited or Wishlist.",
                "type");
        }

        var normalizedNote = NormalizeOptional(note);
        var normalizedDescription = NormalizeOptional(description);
        if (normalizedNote is not null && normalizedDescription is not null
            && !string.Equals(normalizedNote, normalizedDescription, StringComparison.Ordinal))
        {
            return ApplicationResult<ValidatedMemoryInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "Conflicting note and description values were provided.",
                "note");
        }

        var effectiveDescription = normalizedNote ?? normalizedDescription;
        if (effectiveDescription is not null && effectiveDescription.Length > MaxDescriptionLength)
        {
            return ApplicationResult<ValidatedMemoryInput>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationMaxLength,
                $"Note cannot exceed {MaxDescriptionLength} characters.",
                "note");
        }

        var parsedVisibility = MemoryVisibility.CoupleOnly;
        if (!string.IsNullOrWhiteSpace(visibility))
        {
            if (!TryParseVisibility(visibility, out parsedVisibility, out var vStatus, out var vCode, out var vMsg))
            {
                return ApplicationResult<ValidatedMemoryInput>.Failure(vStatus, vCode, vMsg, "visibility");
            }
        }

        if (fileIds is not null)
        {
            if (fileIds.Count > maxImagesPerMemory)
            {
                return ApplicationResult<ValidatedMemoryInput>.Failure(
                    ApplicationResultStatus.UnprocessableEntity,
                    ErrorCodes.MemoryFileLimitExceeded,
                    $"A memory cannot have more than {maxImagesPerMemory} images.",
                    "fileIds");
            }

            if (fileIds.Any(id => id == Guid.Empty))
            {
                return ApplicationResult<ValidatedMemoryInput>.Failure(
                    ApplicationResultStatus.UnprocessableEntity,
                    ErrorCodes.FileAttachInvalidProvenance,
                    "File IDs cannot contain empty GUIDs.",
                    "fileIds");
            }

            if (fileIds.Distinct().Count() != fileIds.Count)
            {
                return ApplicationResult<ValidatedMemoryInput>.Failure(
                    ApplicationResultStatus.UnprocessableEntity,
                    ErrorCodes.FileAttachInvalidProvenance,
                    "Duplicate file IDs are not allowed in the same memory.",
                    "fileIds");
            }
        }

        return ApplicationResult<ValidatedMemoryInput>.Success(new ValidatedMemoryInput(
            trimmedTitle,
            normalizedLocationName,
            latitude,
            longitude,
            memoryDate.Value,
            parsedType,
            effectiveDescription,
            parsedVisibility,
            fileIds));
    }

    private async Task<ApplicationResult<IReadOnlyList<UploadedFile>>> ValidateAndLoadNewAttachmentsAsync(
        IReadOnlyList<Guid> fileIds,
        Guid userId,
        Guid coupleId,
        CancellationToken cancellationToken)
    {
        if (fileIds.Count == 0)
        {
            return ApplicationResult<IReadOnlyList<UploadedFile>>.Success(Array.Empty<UploadedFile>());
        }

        var files = await _dbContext.Files
            .Where(f => fileIds.Contains(f.Id) && !f.IsDeleted)
            .ToListAsync(cancellationToken);

        var filesById = files.ToDictionary(f => f.Id);

        var alreadyInMemoryImages = await _dbContext.MemoryImages
            .AsNoTracking()
            .Where(mi => fileIds.Contains(mi.FileId))
            .Select(mi => mi.FileId)
            .ToListAsync(cancellationToken);

        var alreadyInDatePlans = await _dbContext.DatePlans
            .AsNoTracking()
            .Where(dp => dp.CoverFileId.HasValue && fileIds.Contains(dp.CoverFileId.Value))
            .Select(dp => dp.CoverFileId!.Value)
            .ToListAsync(cancellationToken);

        var alreadyInProfiles = await _dbContext.UserProfiles
            .AsNoTracking()
            .Where(up => up.AvatarFileId.HasValue && fileIds.Contains(up.AvatarFileId.Value))
            .Select(up => up.AvatarFileId!.Value)
            .ToListAsync(cancellationToken);

        var boundElsewhereSet = alreadyInMemoryImages
            .Concat(alreadyInDatePlans)
            .Concat(alreadyInProfiles)
            .ToHashSet();

        var orderedFiles = new List<UploadedFile>(fileIds.Count);
        foreach (var fileId in fileIds)
        {
            if (!filesById.TryGetValue(fileId, out var file))
            {
                return ApplicationResult<IReadOnlyList<UploadedFile>>.Failure(
                    ApplicationResultStatus.NotFound,
                    ErrorCodes.FileNotFound,
                    "One or more attached files were not found.",
                    "fileIds");
            }

            if (file.OwnerUserId != userId)
            {
                var visibleToUser = await IsFileVisibleToUserInCoupleAsync(file, userId, cancellationToken);
                if (!visibleToUser)
                {
                    return ApplicationResult<IReadOnlyList<UploadedFile>>.Failure(
                        ApplicationResultStatus.NotFound,
                        ErrorCodes.FileNotFound,
                        "One or more attached files were not found.",
                        "fileIds");
                }

                return ApplicationResult<IReadOnlyList<UploadedFile>>.Failure(
                    ApplicationResultStatus.UnprocessableEntity,
                    ErrorCodes.FileAttachInvalidProvenance,
                    "You can only attach files that you uploaded.",
                    "fileIds");
            }

            if (file.Purpose != (byte)FilePurpose.MemoryImage)
            {
                return ApplicationResult<IReadOnlyList<UploadedFile>>.Failure(
                    ApplicationResultStatus.UnprocessableEntity,
                    ErrorCodes.FileAttachInvalidProvenance,
                    "Attached file purpose must be MemoryImage.",
                    "fileIds");
            }

            if (file.OriginCoupleId.HasValue && file.OriginCoupleId.Value != coupleId)
            {
                return ApplicationResult<IReadOnlyList<UploadedFile>>.Failure(
                    ApplicationResultStatus.UnprocessableEntity,
                    ErrorCodes.FileAttachInvalidProvenance,
                    "Cannot attach a file that originated from another couple.",
                    "fileIds");
            }

            if (file.BoundCoupleId.HasValue || file.BoundEntityId.HasValue || boundElsewhereSet.Contains(file.Id))
            {
                return ApplicationResult<IReadOnlyList<UploadedFile>>.Failure(
                    ApplicationResultStatus.UnprocessableEntity,
                    ErrorCodes.FileAttachInvalidProvenance,
                    "File has already been bound to an entity or another couple.",
                    "fileIds");
            }

            if (!await _fileContentStore.ExistsAsync(file.StoragePath, cancellationToken))
            {
                return ApplicationResult<IReadOnlyList<UploadedFile>>.Failure(
                    ApplicationResultStatus.InternalServerError,
                    ErrorCodes.FileStorageFailed,
                    "Attached file content is missing from storage.",
                    "fileIds");
            }

            orderedFiles.Add(file);
        }

        return ApplicationResult<IReadOnlyList<UploadedFile>>.Success(orderedFiles);
    }

    private async Task<bool> IsFileVisibleToUserInCoupleAsync(
        UploadedFile file,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var avatarExists = await _dbContext.UserProfiles
            .AsNoTracking()
            .AnyAsync(p => p.AvatarFileId == file.Id && file.Purpose == (byte)FilePurpose.Avatar && file.OwnerUserId == p.UserId, cancellationToken);
        if (avatarExists)
        {
            return true;
        }

        var attachedMemory = await (
            from mi in _dbContext.MemoryImages.AsNoTracking()
            join m in _dbContext.Memories.AsNoTracking() on mi.MemoryId equals m.Id
            where mi.FileId == file.Id && !m.IsDeleted && m.Status == MemoryStatus.Active
            select new { m.CoupleId, m.Visibility, m.CreatedByUserId })
            .FirstOrDefaultAsync(cancellationToken);

        if (attachedMemory is not null)
        {
            var member = await _dbContext.CoupleMembers
                .AsNoTracking()
                .AnyAsync(cm => cm.CoupleId == attachedMemory.CoupleId && cm.UserId == userId, cancellationToken);

            if (!member) return false;
            return attachedMemory.Visibility == MemoryVisibility.CoupleOnly
                || (attachedMemory.Visibility == MemoryVisibility.Private && attachedMemory.CreatedByUserId == userId);
        }

        var attachedDatePlanCoupleId = await _dbContext.DatePlans
            .AsNoTracking()
            .Where(dp => dp.CoverFileId == file.Id && !dp.IsDeleted)
            .Select(dp => (Guid?)dp.CoupleId)
            .FirstOrDefaultAsync(cancellationToken);

        if (attachedDatePlanCoupleId.HasValue)
        {
            return await _dbContext.CoupleMembers
                .AsNoTracking()
                .AnyAsync(cm => cm.CoupleId == attachedDatePlanCoupleId.Value && cm.UserId == userId, cancellationToken);
        }

        return false;
    }

    private async Task<Dictionary<Guid, IReadOnlyList<MemoryImageResponse>>> LoadImagesForMemoriesAsync(
        IReadOnlyCollection<Guid> memoryIds,
        CancellationToken cancellationToken)
    {
        if (memoryIds.Count == 0)
        {
            return new Dictionary<Guid, IReadOnlyList<MemoryImageResponse>>();
        }

        var rows = await (
            from image in _dbContext.MemoryImages.AsNoTracking()
            join file in _dbContext.Files.AsNoTracking() on image.FileId equals file.Id
            where memoryIds.Contains(image.MemoryId) && !file.IsDeleted
            orderby image.SortOrder, image.CreatedAt, image.Id
            select new
            {
                image.MemoryId,
                image.Id,
                image.FileId,
                file.OriginalFileName,
                file.ContentType,
                file.FileSizeBytes,
                image.SortOrder,
                image.Caption
            })
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(r => r.MemoryId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<MemoryImageResponse>)g.Select(r => new MemoryImageResponse(
                    r.Id,
                    r.FileId,
                    $"/api/files/{r.FileId}/content",
                    r.OriginalFileName,
                    r.ContentType,
                    r.FileSizeBytes,
                    r.SortOrder,
                    r.Caption)).ToArray());
    }

    private ApplicationResult<T> MapExceptionFailure<T>(Exception ex)
    {
        var status = _dbExceptionMapper.GetStatusCode(ex);
        var error = _dbExceptionMapper.Map(ex);
        if (error.Code == ErrorCodes.FileAttachInvalidProvenance)
        {
            status = ApplicationResultStatus.UnprocessableEntity;
        }
        return ApplicationResult<T>.Failure(status, error.Code, error.Message, error.Field);
    }

    private static ApplicationResult<T> MemoryNotFoundFailure<T>()
    {
        return ApplicationResult<T>.Failure(
            ApplicationResultStatus.NotFound,
            ErrorCodes.MemoryNotFound,
            "Memory was not found.");
    }

    private static bool IsVisibleToUser(Memory memory, Guid userId)
    {
        if (memory.Visibility == MemoryVisibility.CoupleOnly)
        {
            return true;
        }

        if (memory.Visibility == MemoryVisibility.Private)
        {
            return memory.CreatedByUserId == userId;
        }

        return false;
    }

    private static bool TryParseMemoryType(string raw, out MemoryType type)
    {
        type = default;
        var trimmed = raw.Trim();
        if (string.Equals(trimmed, nameof(MemoryType.Visited), StringComparison.OrdinalIgnoreCase))
        {
            type = MemoryType.Visited;
            return true;
        }

        if (string.Equals(trimmed, nameof(MemoryType.Wishlist), StringComparison.OrdinalIgnoreCase))
        {
            type = MemoryType.Wishlist;
            return true;
        }

        return false;
    }

    private static bool TryParseVisibility(
        string raw,
        out MemoryVisibility visibility,
        out ApplicationResultStatus errorStatus,
        out string errorCode,
        out string errorMessage)
    {
        visibility = default;
        var trimmed = raw.Trim();

        if (string.Equals(trimmed, nameof(MemoryVisibility.CoupleOnly), StringComparison.OrdinalIgnoreCase))
        {
            visibility = MemoryVisibility.CoupleOnly;
            errorStatus = ApplicationResultStatus.Ok;
            errorCode = string.Empty;
            errorMessage = string.Empty;
            return true;
        }

        if (string.Equals(trimmed, nameof(MemoryVisibility.Private), StringComparison.OrdinalIgnoreCase))
        {
            visibility = MemoryVisibility.Private;
            errorStatus = ApplicationResultStatus.Ok;
            errorCode = string.Empty;
            errorMessage = string.Empty;
            return true;
        }

        if (string.Equals(trimmed, nameof(MemoryVisibility.Public), StringComparison.OrdinalIgnoreCase))
        {
            errorStatus = ApplicationResultStatus.UnprocessableEntity;
            errorCode = ErrorCodes.MemoryPublicSharingNotAllowed;
            errorMessage = "Public memory sharing is not allowed in Phase 2.";
            return false;
        }

        errorStatus = ApplicationResultStatus.ValidationError;
        errorCode = ErrorCodes.ValidationInvalidFormat;
        errorMessage = "Visibility must be CoupleOnly or Private.";
        return false;
    }

    private static IQueryable<Memory> ApplySorting(IQueryable<Memory> query, string sortBy, bool ascending)
    {
        return sortBy.ToLowerInvariant() switch
        {
            "createdat" => ascending
                ? query.OrderBy(m => m.CreatedAt).ThenBy(m => m.Id)
                : query.OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id),
            "title" => ascending
                ? query.OrderBy(m => m.Title).ThenBy(m => m.Id)
                : query.OrderByDescending(m => m.Title).ThenByDescending(m => m.Id),
            "updatedat" => ascending
                ? query.OrderBy(m => m.UpdatedAt ?? m.CreatedAt).ThenBy(m => m.Id)
                : query.OrderByDescending(m => m.UpdatedAt ?? m.CreatedAt).ThenByDescending(m => m.Id),
            _ => ascending
                ? query.OrderBy(m => m.MemoryDate).ThenBy(m => m.CreatedAt).ThenBy(m => m.Id)
                : query.OrderByDescending(m => m.MemoryDate).ThenByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id)
        };
    }

    private static MemoryImageResponse ToImageResponse(Guid imageId, UploadedFile file, int sortOrder, string? caption)
    {
        return new MemoryImageResponse(
            imageId,
            file.Id,
            $"/api/files/{file.Id}/content",
            file.OriginalFileName,
            file.ContentType,
            file.FileSizeBytes,
            sortOrder,
            caption);
    }

    private static MemoryDetailResponse ToDetailResponse(Memory memory, IReadOnlyList<MemoryImageResponse> images)
    {
        return new MemoryDetailResponse(
            memory.Id,
            memory.CoupleId,
            memory.Title,
            memory.LocationName,
            memory.Latitude,
            memory.Longitude,
            memory.MemoryDate,
            memory.Type.ToString(),
            memory.Description,
            memory.IsFavorite,
            memory.Visibility.ToString(),
            memory.Status.ToString(),
            memory.CreatedByUserId,
            memory.UpdatedByUserId,
            UtcDateTimeHelper.NormalizeUtc(memory.CreatedAt),
            UtcDateTimeHelper.NormalizeUtc(memory.UpdatedAt),
            images);
    }

    private static string SerializeAuditSnapshot(Memory memory, Guid[] fileIds)
    {
        // Do not persist Private memory title/location/description text in shared audit payloads
        if (memory.Visibility == MemoryVisibility.Private)
        {
            return JsonSerializer.Serialize(new
            {
                memory.CoupleId,
                Type = memory.Type.ToString(),
                Visibility = memory.Visibility.ToString(),
                memory.MemoryDate,
                ImageCount = fileIds.Length
            });
        }

        return JsonSerializer.Serialize(new
        {
            memory.CoupleId,
            memory.Title,
            memory.LocationName,
            memory.Latitude,
            memory.Longitude,
            memory.MemoryDate,
            Type = memory.Type.ToString(),
            Visibility = memory.Visibility.ToString(),
            FileIds = fileIds
        });
    }

    private static string? NormalizeOptional(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
