using System.Text.Json;
using DatingWeb.Application.Common;
using DatingWeb.Application.Files;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DatingWeb.Infrastructure.Files;

public sealed class FileStorageService : IFileStorageService, IFileApplicationService
{
    private readonly DatingWebDbContext _dbContext;
    private readonly IFileContentStore _contentStore;
    private readonly FileStorageOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly IAuditWriter _auditWriter;
    private readonly IDbExceptionMapper _dbExceptionMapper;
    private readonly IAppSettingReader? _appSettingReader;
    private readonly ILogger<FileStorageService>? _logger;

    public FileStorageService(
        DatingWebDbContext dbContext,
        IFileContentStore contentStore,
        IOptions<FileStorageOptions> options,
        TimeProvider timeProvider,
        IAuditWriter auditWriter,
        IDbExceptionMapper dbExceptionMapper,
        IAppSettingReader? appSettingReader = null,
        ILogger<FileStorageService>? logger = null)
    {
        _dbContext = dbContext;
        _contentStore = contentStore;
        _options = options.Value;
        _timeProvider = timeProvider;
        _auditWriter = auditWriter;
        _dbExceptionMapper = dbExceptionMapper;
        _appSettingReader = appSettingReader;
        _logger = logger;
    }

    public async Task<ApplicationResult<UploadedFileDto>> UploadAsync(
        Stream? contentStream,
        string? originalFileName,
        string? contentType,
        string? purpose,
        Guid ownerUserId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(purpose))
        {
            return ApplicationResult<UploadedFileDto>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "File purpose is required.",
                "purpose");
        }

        if (!FileValidationHelper.TryParsePurpose(purpose, out var parsedPurpose))
        {
            return ApplicationResult<UploadedFileDto>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "Purpose must be Avatar, MemoryImage, DatePlanCover, CoupleHeroBackground, or SupportAttachment.",
                "purpose");
        }

        try
        {
            var dto = await UploadAsync(
                contentStream!,
                originalFileName ?? string.Empty,
                contentType ?? string.Empty,
                parsedPurpose,
                ownerUserId,
                cancellationToken);

            return ApplicationResult<UploadedFileDto>.Success(dto, ApplicationResultStatus.Created);
        }
        catch (FileOperationException ex)
        {
            return ex.ToFailure<UploadedFileDto>();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger?.LogError(ex, "Unexpected failure while uploading file for purpose {Purpose}.", parsedPurpose);
            var mappedStatus = _dbExceptionMapper.GetStatusCode(ex);
            var mappedError = _dbExceptionMapper.Map(ex, ErrorCodes.FileConcurrencyConflict);
            return ApplicationResult<UploadedFileDto>.Failure(
                mappedStatus,
                mappedError.Code,
                mappedError.Message,
                mappedError.Field);
        }
    }

    public async Task<ApplicationResult<FileDownloadResult>> GetContentAsync(
        Guid fileId,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await GetContentAsyncCore(fileId, currentUserId, cancellationToken);
            if (result is null)
            {
                return ApplicationResult<FileDownloadResult>.Failure(
                    ApplicationResultStatus.NotFound,
                    ErrorCodes.FileNotFound,
                    "File was not found.");
            }

            return ApplicationResult<FileDownloadResult>.Success(result);
        }
        catch (FileOperationException ex)
        {
            return ex.ToFailure<FileDownloadResult>();
        }
    }

    public async Task<UploadedFileDto> UploadAsync(
        Stream contentStream,
        string originalFileName,
        string contentType,
        FilePurpose purpose,
        Guid ownerUserId,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(purpose))
        {
            throw new FileOperationException(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "Purpose must be Avatar, MemoryImage, DatePlanCover, CoupleHeroBackground, or SupportAttachment.",
                "purpose");
        }

        if (ownerUserId == Guid.Empty)
        {
            throw new FileOperationException(
                ApplicationResultStatus.Unauthorized,
                ErrorCodes.FileOwnerRequired,
                "Authenticated file owner is required.");
        }

        var ownerIsActive = await _dbContext.Users
            .AsNoTracking()
            .AnyAsync(u => u.Id == ownerUserId && !u.IsDeleted && u.Status == UserStatus.Active, cancellationToken);

        if (!ownerIsActive)
        {
            throw new FileOperationException(
                ApplicationResultStatus.Unauthorized,
                ErrorCodes.FileOwnerRequired,
                "Authenticated file owner is invalid or inactive.");
        }

        if (_options.MaxUnattachedFilesPerUser > 0)
        {
            var pendingUnattachedCount = await _dbContext.Files
                .AsNoTracking()
                .CountAsync(
                    f => f.OwnerUserId == ownerUserId
                        && !f.IsDeleted
                        && f.BoundEntityId == null
                        && !_dbContext.UserProfiles.Any(up => up.AvatarFileId == f.Id)
                        && !_dbContext.MemoryImages.Any(mi => mi.FileId == f.Id)
                        && !_dbContext.DatePlans.Any(dp => dp.CoverFileId == f.Id)
                        && !_dbContext.CoupleMembers.Any(cm => cm.HeroBackgroundFileId == f.Id)
                        && !_dbContext.CoupleHeroSyncRequests.Any(sr => sr.FileId == f.Id)
                        && !_dbContext.SupportTicketMessages.Any(sm => sm.AttachmentFileId == f.Id),
                    cancellationToken);

            if (pendingUnattachedCount >= _options.MaxUnattachedFilesPerUser)
            {
                throw new FileOperationException(
                    ApplicationResultStatus.Conflict,
                    ErrorCodes.CommonConflict,
                    $"You have reached the limit of {_options.MaxUnattachedFilesPerUser} pending unattached uploads. Please attach existing uploads before uploading more.");
            }
        }

        long? maxBytesOverride = null;
        if (purpose != FilePurpose.Avatar && _appSettingReader is not null)
        {
            var fallbackMb = Math.Max(1, (int)Math.Ceiling(_options.GetMaxSizeBytes(purpose) / (1024d * 1024d)));
            var configuredMb = await _appSettingReader.GetIntAsync(
                AppSettingKeys.FileMaxUploadSizeMb,
                fallbackMb,
                min: 1,
                max: 50,
                cancellationToken: cancellationToken);
            maxBytesOverride = configuredMb * 1024L * 1024L;
        }

        await using var validated = await FileValidationHelper.ValidateAndStageToTempFileAsync(
            contentStream,
            originalFileName,
            contentType,
            purpose,
            _options,
            cancellationToken,
            maxBytesOverride);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var fileId = Guid.NewGuid();
        var storedFileName = $"{Guid.NewGuid():N}{validated.NormalizedExtension}";
        var purposeFolder = purpose switch
        {
            FilePurpose.Avatar => "avatars",
            FilePurpose.MemoryImage => "memory-images",
            FilePurpose.DatePlanCover => "date-plan-covers",
            FilePurpose.CoupleHeroBackground => "couple-hero-backgrounds",
            FilePurpose.SupportAttachment => "support-attachments",
            _ => "other"
        };
        var storagePath = $"{purposeFolder}/{now:yyyy}/{now:MM}/{storedFileName}";

        Guid? originCoupleId = null;
        if (purpose != FilePurpose.Avatar && purpose != FilePurpose.SupportAttachment)
        {
            originCoupleId = await (
                from member in _dbContext.CoupleMembers.AsNoTracking()
                join couple in _dbContext.Couples.AsNoTracking() on member.CoupleId equals couple.Id
                where member.UserId == ownerUserId
                    && member.Status == CoupleMemberStatus.Active
                    && couple.Status == CoupleStatus.Active
                    && !couple.IsDeleted
                select (Guid?)couple.Id)
                .FirstOrDefaultAsync(cancellationToken);
        }

        try
        {
            await _contentStore.SaveAsync(validated.Content, storagePath, validated.SizeBytes, cancellationToken);
        }
        catch (Exception ex) when (ex is not FileOperationException and not OperationCanceledException)
        {
            _logger?.LogError(ex, "Failed to persist uploaded file content for purpose {Purpose}.", purpose);
            throw new FileOperationException(
                ApplicationResultStatus.InternalServerError,
                ErrorCodes.FileStorageFailed,
                "Failed to persist file content to storage provider.",
                innerException: ex);
        }

        var entity = UploadedFile.Create(
            fileId,
            ownerUserId,
            validated.SafeOriginalFileName,
            storedFileName,
            validated.NormalizedContentType,
            validated.SizeBytes,
            _contentStore.ProviderName,
            storagePath,
            (byte)purpose,
            validated.Sha256Hash,
            originCoupleId,
            now);

        await using var transaction = _dbContext.Database.IsSqlServer()
            ? await _dbContext.Database.BeginTransactionAsync(cancellationToken)
            : null;
        try
        {
            _dbContext.Files.Add(entity);
            _auditWriter.Stage(
                ownerUserId,
                "File.Uploaded",
                "UploadedFile",
                entity.Id,
                null,
                JsonSerializer.Serialize(new
                {
                    Purpose = purpose.ToString(),
                    ContentType = entity.ContentType,
                    FileSizeBytes = entity.FileSizeBytes,
                    OriginCoupleId = entity.OriginCoupleId
                }),
                eventId: Guid.NewGuid());

            await _dbContext.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
        }
        catch
        {
            if (transaction is not null)
            {
                try
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                }
                catch (Exception rollbackEx)
                {
                    _logger?.LogWarning(rollbackEx, "Failed to rollback file upload transaction for file {FileId}.", entity.Id);
                }
            }

            _dbContext.ChangeTracker.Clear();
            await _contentStore.DeleteIfExistsAsync(storagePath, CancellationToken.None);
            throw;
        }

        return new UploadedFileDto(
            entity.Id,
            entity.OriginalFileName,
            entity.ContentType,
            entity.FileSizeBytes,
            UtcDateTimeHelper.NormalizeUtc(entity.CreatedAt));
    }

    Task<FileDownloadResult?> IFileStorageService.GetContentAsync(
        Guid fileId,
        Guid currentUserId,
        CancellationToken cancellationToken)
    {
        return GetContentAsyncCore(fileId, currentUserId, cancellationToken);
    }

    public Task ValidateFileOwnershipAndPurposeAsync(
        Guid fileId,
        FilePurpose expectedPurpose,
        Guid expectedOwnerUserId,
        CancellationToken cancellationToken = default)
    {
        return ValidateFilesOwnershipAndPurposeAsync(
            [fileId],
            expectedPurpose,
            expectedOwnerUserId,
            cancellationToken);
    }

    public async Task ValidateFilesOwnershipAndPurposeAsync(
        IReadOnlyList<Guid> fileIds,
        FilePurpose expectedPurpose,
        Guid expectedOwnerUserId,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(expectedPurpose))
        {
            throw new FileOperationException(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "Expected file purpose is invalid.",
                "fileId");
        }

        if (fileIds is null || fileIds.Count == 0)
        {
            return;
        }

        var distinctIds = fileIds.Distinct().ToArray();

        // Batch load files (1 query)
        var files = await _dbContext.Files
            .AsNoTracking()
            .Where(f => distinctIds.Contains(f.Id) && !f.IsDeleted)
            .ToListAsync(cancellationToken);

        var filesById = files.ToDictionary(f => f.Id);

        foreach (var fileId in fileIds)
        {
            if (!filesById.TryGetValue(fileId, out var file))
            {
                throw new FileOperationException(
                    ApplicationResultStatus.NotFound,
                    ErrorCodes.FileNotFound,
                    "File was not found.",
                    "fileId");
            }

            if (file.OwnerUserId != expectedOwnerUserId)
            {
                var canReadFile = await IsCallerAuthorizedToReadAsync(
                    file,
                    expectedOwnerUserId,
                    cancellationToken,
                    recordEvidenceAudit: false);
                if (!canReadFile)
                {
                    throw new FileOperationException(
                        ApplicationResultStatus.NotFound,
                        ErrorCodes.FileNotFound,
                        "File was not found.",
                        "fileId");
                }

                throw new FileOperationException(
                    ApplicationResultStatus.UnprocessableEntity,
                    ErrorCodes.FileAttachInvalidProvenance,
                    "Only the file uploader can attach this file.",
                    "fileId");
            }

            if (file.Purpose != (byte)expectedPurpose)
            {
                throw new FileOperationException(
                    ApplicationResultStatus.UnprocessableEntity,
                    ErrorCodes.FileAttachInvalidProvenance,
                    "File purpose does not match the target entity.",
                    "fileId");
            }
        }

        Guid? activeCoupleId = null;
        if (expectedPurpose != FilePurpose.Avatar && expectedPurpose != FilePurpose.SupportAttachment)
        {
            activeCoupleId = await (
                from member in _dbContext.CoupleMembers.AsNoTracking()
                join couple in _dbContext.Couples.AsNoTracking() on member.CoupleId equals couple.Id
                where member.UserId == expectedOwnerUserId
                    && member.Status == CoupleMemberStatus.Active
                    && couple.Status == CoupleStatus.Active
                    && !couple.IsDeleted
                select (Guid?)couple.Id)
                .FirstOrDefaultAsync(cancellationToken);

            if (!activeCoupleId.HasValue)
            {
                var hasAnyCouple = await _dbContext.CoupleMembers
                    .AsNoTracking()
                    .AnyAsync(m => m.UserId == expectedOwnerUserId, cancellationToken);

                if (hasAnyCouple)
                {
                    throw new FileOperationException(
                        ApplicationResultStatus.Conflict,
                        ErrorCodes.CoupleDisconnectedReadonly,
                        "Couple is disconnected, cannot attach file.",
                        "fileId");
                }

                throw new FileOperationException(
                    ApplicationResultStatus.NotFound,
                    ErrorCodes.CoupleNotFound,
                    "Active couple was not found.",
                    "fileId");
            }
        }

        // Batch check existing attachments across all target tables (O(1) queries regardless of file count)
        var attachedMemoryIds = (await _dbContext.MemoryImages
            .AsNoTracking()
            .Where(mi => distinctIds.Contains(mi.FileId))
            .Select(mi => mi.FileId)
            .ToListAsync(cancellationToken))
            .ToHashSet();

        var attachedDatePlanIds = (await _dbContext.DatePlans
            .AsNoTracking()
            .Where(dp => dp.CoverFileId.HasValue && distinctIds.Contains(dp.CoverFileId.Value))
            .Select(dp => dp.CoverFileId!.Value)
            .ToListAsync(cancellationToken))
            .ToHashSet();

        var attachedHeroIds = (await _dbContext.CoupleMembers
            .AsNoTracking()
            .Where(cm => cm.HeroBackgroundFileId.HasValue && distinctIds.Contains(cm.HeroBackgroundFileId.Value))
            .Select(cm => cm.HeroBackgroundFileId!.Value)
            .ToListAsync(cancellationToken))
            .ToHashSet();

        var attachedSyncIds = (await _dbContext.CoupleHeroSyncRequests
            .AsNoTracking()
            .Where(sr => distinctIds.Contains(sr.FileId))
            .Select(sr => sr.FileId)
            .ToListAsync(cancellationToken))
            .ToHashSet();

        var attachedTicketIds = (await _dbContext.SupportTicketMessages
            .AsNoTracking()
            .Where(sm => sm.AttachmentFileId.HasValue && distinctIds.Contains(sm.AttachmentFileId.Value))
            .Select(sm => sm.AttachmentFileId!.Value)
            .ToListAsync(cancellationToken))
            .ToHashSet();

        var attachedProfileQuery = expectedPurpose == FilePurpose.Avatar
            ? _dbContext.UserProfiles.AsNoTracking()
                .Where(up => up.AvatarFileId.HasValue
                    && distinctIds.Contains(up.AvatarFileId.Value)
                    && up.UserId != expectedOwnerUserId)
            : _dbContext.UserProfiles.AsNoTracking()
                .Where(up => up.AvatarFileId.HasValue && distinctIds.Contains(up.AvatarFileId.Value));

        var attachedProfileIds = (await attachedProfileQuery
            .Select(up => up.AvatarFileId!.Value)
            .ToListAsync(cancellationToken))
            .ToHashSet();

        foreach (var fileId in fileIds)
        {
            var file = filesById[fileId];

            if (activeCoupleId.HasValue
                && file.OriginCoupleId.HasValue
                && file.OriginCoupleId.Value != activeCoupleId.Value)
            {
                throw new FileOperationException(
                    ApplicationResultStatus.UnprocessableEntity,
                    ErrorCodes.FileAttachInvalidProvenance,
                    "File originated from another couple and cannot be attached here.",
                    "fileId");
            }

            var isAttachedElsewhere = file.BoundCoupleId.HasValue
                || file.BoundEntityId.HasValue
                || attachedMemoryIds.Contains(fileId)
                || attachedDatePlanIds.Contains(fileId)
                || attachedHeroIds.Contains(fileId)
                || attachedSyncIds.Contains(fileId)
                || attachedTicketIds.Contains(fileId)
                || attachedProfileIds.Contains(fileId);

            if (isAttachedElsewhere)
            {
                var errorMessage = expectedPurpose switch
                {
                    FilePurpose.Avatar => "File cannot be attached as an avatar.",
                    FilePurpose.SupportAttachment => "File has already been attached to another entity.",
                    _ when file.BoundCoupleId.HasValue || file.BoundEntityId.HasValue => "File has already been attached to another entity.",
                    _ => "File is already attached to another entity."
                };

                throw new FileOperationException(
                    ApplicationResultStatus.UnprocessableEntity,
                    ErrorCodes.FileAttachInvalidProvenance,
                    errorMessage,
                    "fileId");
            }
        }

        foreach (var fileId in distinctIds)
        {
            var file = filesById[fileId];
            if (!await _contentStore.ExistsAsync(file.StoragePath, cancellationToken))
            {
                throw new FileOperationException(
                    ApplicationResultStatus.InternalServerError,
                    ErrorCodes.FileStorageFailed,
                    "Stored file content is missing from storage.",
                    "fileId");
            }
        }
    }

    private async Task<FileDownloadResult?> GetContentAsyncCore(
        Guid fileId,
        Guid currentUserId,
        CancellationToken cancellationToken)
    {
        if (currentUserId == Guid.Empty)
        {
            return null;
        }

        var file = await _dbContext.Files
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == fileId && !f.IsDeleted, cancellationToken);

        if (file is null)
        {
            return null;
        }

        var authorized = await IsCallerAuthorizedToReadAsync(
            file,
            currentUserId,
            cancellationToken,
            recordEvidenceAudit: true);
        if (!authorized)
        {
            return null;
        }

        var stream = await _contentStore.OpenReadAsync(file.StoragePath, cancellationToken);
        if (stream is null)
        {
            throw new FileOperationException(
                ApplicationResultStatus.InternalServerError,
                ErrorCodes.FileStorageFailed,
                "Stored file content could not be retrieved.");
        }

        return new FileDownloadResult(stream, file.ContentType, file.OriginalFileName);
    }

    private async Task<bool> IsCallerAuthorizedToReadAsync(
        UploadedFile file,
        Guid currentUserId,
        CancellationToken cancellationToken,
        bool recordEvidenceAudit = false)
    {
        // 1. Check active Avatar attachment in UserProfiles
        var avatarOwnerUserId = await (
            from profile in _dbContext.UserProfiles.AsNoTracking()
            join user in _dbContext.Users.AsNoTracking() on profile.UserId equals user.Id
            where profile.AvatarFileId == file.Id
                && !user.IsDeleted
                && user.Status != UserStatus.Deleted
            select (Guid?)profile.UserId)
            .FirstOrDefaultAsync(cancellationToken);

        if (avatarOwnerUserId.HasValue)
        {
            // Never turn UserProfile.AvatarFileId into a bypass for non-avatar or unowned files
            return file.Purpose == (byte)FilePurpose.Avatar
                && file.OwnerUserId == avatarOwnerUserId.Value;
        }

        // 2. Check MemoryImage attachment
        var memoryAttachment = await (
            from mi in _dbContext.MemoryImages.AsNoTracking()
            join m in _dbContext.Memories.AsNoTracking() on mi.MemoryId equals m.Id
            join c in _dbContext.Couples.AsNoTracking() on m.CoupleId equals c.Id
            where mi.FileId == file.Id
            select new
            {
                MemoryId = m.Id,
                m.CoupleId,
                m.Visibility,
                m.Status,
                m.CreatedByUserId,
                MemoryDeleted = m.IsDeleted,
                CoupleDeleted = c.IsDeleted
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (memoryAttachment is not null)
        {
            if (file.Purpose != (byte)FilePurpose.MemoryImage
                || memoryAttachment.MemoryDeleted
                || memoryAttachment.CoupleDeleted)
            {
                return false;
            }

            if (memoryAttachment.Status == MemoryStatus.Active)
            {
                var isCoupleMember = await _dbContext.CoupleMembers
                    .AsNoTracking()
                    .AnyAsync(cm => cm.CoupleId == memoryAttachment.CoupleId && cm.UserId == currentUserId, cancellationToken);

                if (isCoupleMember)
                {
                    if (memoryAttachment.Visibility == MemoryVisibility.Private)
                    {
                        return memoryAttachment.CreatedByUserId == currentUserId;
                    }

                    if (memoryAttachment.Visibility == MemoryVisibility.CoupleOnly)
                    {
                        return true;
                    }
                }
            }

            // Scoped moderation access: ONLY when Memory is linked to a Report and caller has moderation/report permission.
            var hasReport = await _dbContext.Reports
                .AsNoTracking()
                .AnyAsync(
                    r => r.TargetType == ReportTargetType.Memory && r.TargetId == memoryAttachment.MemoryId,
                    cancellationToken);

            if (hasReport && await UserHasAnyPermissionAsync(
                    currentUserId,
                    [AuthPolicies.CanManageReports, AuthPolicies.CanModerateUserContent],
                    cancellationToken))
            {
                if (recordEvidenceAudit)
                {
                    await TryRecordEvidenceAuditAsync(currentUserId, file.Id, "Memory", memoryAttachment.MemoryId, cancellationToken);
                }

                return true;
            }

            return false;
        }

        // 3. Check DatePlanCover attachment
        var datePlanAttachment = await (
            from dp in _dbContext.DatePlans.AsNoTracking()
            join c in _dbContext.Couples.AsNoTracking() on dp.CoupleId equals c.Id
            where dp.CoverFileId == file.Id
            select new
            {
                DatePlanId = dp.Id,
                dp.CoupleId,
                PlanDeleted = dp.IsDeleted,
                CoupleDeleted = c.IsDeleted
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (datePlanAttachment is not null)
        {
            if (file.Purpose != (byte)FilePurpose.DatePlanCover
                || datePlanAttachment.PlanDeleted
                || datePlanAttachment.CoupleDeleted)
            {
                return false;
            }

            var isCoupleMember = await _dbContext.CoupleMembers
                .AsNoTracking()
                .AnyAsync(cm => cm.CoupleId == datePlanAttachment.CoupleId && cm.UserId == currentUserId, cancellationToken);

            if (isCoupleMember)
            {
                return true;
            }

            var hasDiaryReport = await (
                from r in _dbContext.Reports.AsNoTracking()
                join dn in _dbContext.DatePlanDiaryNotes.AsNoTracking() on r.TargetId equals dn.Id
                where r.TargetType == ReportTargetType.Diary && dn.DatePlanId == datePlanAttachment.DatePlanId
                select r.Id)
                .AnyAsync(cancellationToken);

            if (hasDiaryReport && await UserHasAnyPermissionAsync(
                    currentUserId,
                    [AuthPolicies.CanManageReports, AuthPolicies.CanModerateUserContent],
                    cancellationToken))
            {
                if (recordEvidenceAudit)
                {
                    await TryRecordEvidenceAuditAsync(currentUserId, file.Id, "DatePlan", datePlanAttachment.DatePlanId, cancellationToken);
                }

                return true;
            }

            return false;
        }

        // 4. Check CoupleHeroBackground attachment or pending partner sync preview
        var isAttachedHeroMember = await (
            from cm in _dbContext.CoupleMembers.AsNoTracking()
            join c in _dbContext.Couples.AsNoTracking() on cm.CoupleId equals c.Id
            where cm.HeroBackgroundFileId == file.Id
                && cm.UserId == currentUserId
                && !c.IsDeleted
            select cm.Id)
            .AnyAsync(cancellationToken);

        if (isAttachedHeroMember)
        {
            return file.Purpose == (byte)FilePurpose.CoupleHeroBackground;
        }

        var isPendingHeroSyncTarget = await (
            from sr in _dbContext.CoupleHeroSyncRequests.AsNoTracking()
            join c in _dbContext.Couples.AsNoTracking() on sr.CoupleId equals c.Id
            where sr.FileId == file.Id
                && sr.Status == CoupleHeroSyncRequestStatus.Pending
                && sr.TargetUserId == currentUserId
                && c.Status == CoupleStatus.Active
                && !c.IsDeleted
            select sr.Id)
            .AnyAsync(cancellationToken);

        if (isPendingHeroSyncTarget)
        {
            return file.Purpose == (byte)FilePurpose.CoupleHeroBackground;
        }

        // 5. Check SupportTicketMessage attachment
        var supportAttachment = await (
            from sm in _dbContext.SupportTicketMessages.AsNoTracking()
            join st in _dbContext.SupportTickets.AsNoTracking() on sm.TicketId equals st.Id
            where sm.AttachmentFileId == file.Id
            select new { st.UserId, st.Id })
            .FirstOrDefaultAsync(cancellationToken);

        if (supportAttachment is not null)
        {
            if (file.Purpose != (byte)FilePurpose.SupportAttachment)
            {
                return false;
            }

            if (supportAttachment.UserId == currentUserId)
            {
                return true;
            }

            return await UserHasAnyPermissionAsync(
                currentUserId,
                [AuthPolicies.CanManageSupportTickets],
                cancellationToken);
        }

        // 6. Unattached or owner-uploaded file: ONLY uploader can read
        return file.OwnerUserId.HasValue && file.OwnerUserId.Value == currentUserId;
    }

    private async Task<bool> UserHasAnyPermissionAsync(
        Guid userId,
        string[] permissionCodes,
        CancellationToken cancellationToken)
    {
        return await (
            from ur in _dbContext.UserRoles.AsNoTracking()
            join rp in _dbContext.RolePermissions.AsNoTracking() on ur.RoleId equals rp.RoleId
            join p in _dbContext.Permissions.AsNoTracking() on rp.PermissionId equals p.Id
            where ur.UserId == userId && permissionCodes.Contains(p.Code)
            select p.Id)
            .AnyAsync(cancellationToken);
    }

    private async Task TryRecordEvidenceAuditAsync(
        Guid actorUserId,
        Guid fileId,
        string targetType,
        Guid targetId,
        CancellationToken cancellationToken)
    {
        try
        {
            _auditWriter.Stage(
                actorUserId,
                "Moderation.EvidenceFile.Viewed",
                "UploadedFile",
                fileId,
                null,
                JsonSerializer.Serialize(new { TargetType = targetType, TargetId = targetId }),
                eventId: Guid.NewGuid());
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger?.LogWarning(ex, "Failed to record moderation evidence audit for file {FileId}.", fileId);
            _dbContext.ChangeTracker.Clear();
        }
    }
}
