using DatingWeb.Application.Common;
using DatingWeb.Application.Files;
using DatingWeb.Application.Profile;
using DatingWeb.Contracts.Profile;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Auth;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DatingWeb.Infrastructure.Profile;

public sealed class ProfileService : IProfileService
{
    private readonly DatingWebDbContext _dbContext;
    private readonly IAuraIdGenerator _auraIdGenerator;
    private readonly AuthOptions _authOptions;
    private readonly TimeProvider _timeProvider;
    private readonly IRealtimeCoupleNotifier? _realtimeNotifier;
    private readonly IAppSettingReader? _appSettingReader;
    private readonly IFileStorageService? _fileStorageService;

    public ProfileService(
        DatingWebDbContext dbContext,
        IAuraIdGenerator auraIdGenerator,
        IOptions<AuthOptions> authOptions,
        TimeProvider? timeProvider = null,
        IRealtimeCoupleNotifier? realtimeNotifier = null,
        IAppSettingReader? appSettingReader = null,
        IFileStorageService? fileStorageService = null)
    {
        _dbContext = dbContext;
        _auraIdGenerator = auraIdGenerator;
        _authOptions = authOptions.Value;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _realtimeNotifier = realtimeNotifier;
        _appSettingReader = appSettingReader;
        _fileStorageService = fileStorageService;
    }

    public async Task<ApplicationResult<CurrentProfileResponse>> GetCurrentProfileAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        var profileResult = await EnsureProfileAsync(userId, cancellationToken);
        if (!profileResult.IsSuccess || profileResult.Value is null)
        {
            return ApplicationResult<CurrentProfileResponse>.Failure(
                profileResult.Status,
                profileResult.Error?.Code ?? ErrorCodes.ProfileNotFound,
                profileResult.Error?.Message ?? "Profile was not found.",
                profileResult.Error?.Field,
                profileResult.Error?.Details);
        }

        var response = await BuildCurrentProfileResponseAsync(profileResult.Value, cancellationToken);
        return ApplicationResult<CurrentProfileResponse>.Success(response);
    }

    public async Task<ApplicationResult<CurrentProfileResponse>> UpdateProfileAsync(
        Guid userId,
        UpdateProfileRequest request,
        CancellationToken cancellationToken)
    {
        var validationError = ValidateUpdateRequest(request);
        if (validationError is not null)
        {
            return ApplicationResult<CurrentProfileResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                validationError.Code,
                validationError.Message,
                validationError.Field);
        }

        var profileResult = await EnsureProfileAsync(userId, cancellationToken);
        if (!profileResult.IsSuccess || profileResult.Value is null)
        {
            return ApplicationResult<CurrentProfileResponse>.Failure(
                profileResult.Status,
                profileResult.Error?.Code ?? ErrorCodes.ProfileNotFound,
                profileResult.Error?.Message ?? "Profile was not found.",
                profileResult.Error?.Field,
                profileResult.Error?.Details);
        }

        if (request.AvatarFileId.HasValue)
        {
            var avatarFileId = request.AvatarFileId.Value;
            if (_fileStorageService is not null)
            {
                try
                {
                    await _fileStorageService.ValidateFileOwnershipAndPurposeAsync(
                        avatarFileId,
                        FilePurpose.Avatar,
                        userId,
                        cancellationToken);
                }
                catch (FileOperationException ex) when (ex.Status != ApplicationResultStatus.InternalServerError)
                {
                    return ApplicationResult<CurrentProfileResponse>.Failure(
                        ApplicationResultStatus.ValidationError,
                        ErrorCodes.ProfileAvatarInvalidFile,
                        "Avatar file is invalid.",
                        nameof(UpdateProfileRequest.AvatarFileId));
                }
                catch (FileOperationException ex)
                {
                    return ex.ToFailure<CurrentProfileResponse>();
                }
            }
            else
            {
                var avatarFile = await _dbContext.Files
                    .AsNoTracking()
                    .FirstOrDefaultAsync(file => file.Id == avatarFileId && !file.IsDeleted, cancellationToken);

                var validAvatar = avatarFile is not null
                    && avatarFile.OwnerUserId == userId
                    && avatarFile.Purpose == (byte)FilePurpose.Avatar
                    && !avatarFile.BoundCoupleId.HasValue
                    && !avatarFile.BoundEntityId.HasValue
                    && !await _dbContext.MemoryImages.AsNoTracking().AnyAsync(mi => mi.FileId == avatarFileId, cancellationToken)
                    && !await _dbContext.DatePlans.AsNoTracking().AnyAsync(dp => dp.CoverFileId == avatarFileId, cancellationToken)
                    && !await _dbContext.CoupleMembers.AsNoTracking().AnyAsync(cm => cm.HeroBackgroundFileId == avatarFileId, cancellationToken)
                    && !await _dbContext.CoupleHeroSyncRequests.AsNoTracking().AnyAsync(sr => sr.FileId == avatarFileId, cancellationToken)
                    && !await _dbContext.SupportTicketMessages.AsNoTracking().AnyAsync(sm => sm.AttachmentFileId == avatarFileId, cancellationToken)
                    && !await _dbContext.UserProfiles.AsNoTracking().AnyAsync(up => up.AvatarFileId == avatarFileId && up.UserId != userId, cancellationToken);

                if (!validAvatar)
                {
                    return ApplicationResult<CurrentProfileResponse>.Failure(
                        ApplicationResultStatus.ValidationError,
                        ErrorCodes.ProfileAvatarInvalidFile,
                        "Avatar file is invalid.",
                        nameof(UpdateProfileRequest.AvatarFileId));
                }
            }
        }

        var profile = profileResult.Value;
        var previousDisplayName = profile.DisplayName;
        var previousAvatarFileId = profile.AvatarFileId;

        profile.UpdateProfile(
            request.DisplayName.Trim(),
            NormalizeOptional(request.Bio),
            request.BirthDate,
            request.AvatarFileId,
            request.Gender,
            _timeProvider.GetUtcNow().UtcDateTime);

        await _dbContext.SaveChangesAsync(cancellationToken);

        var response = await BuildCurrentProfileResponseAsync(profile, cancellationToken);

        if (_realtimeNotifier is not null
            && response.ActiveCoupleId.HasValue
            && (!string.Equals(previousDisplayName, profile.DisplayName, StringComparison.Ordinal)
                || previousAvatarFileId != profile.AvatarFileId))
        {
            var partnerUserIds = await _dbContext.CoupleMembers
                .AsNoTracking()
                .Where(m => m.CoupleId == response.ActiveCoupleId.Value
                    && m.Status == CoupleMemberStatus.Active
                    && m.UserId != userId)
                .Select(m => m.UserId)
                .ToArrayAsync(CancellationToken.None);

            if (partnerUserIds.Length > 0)
            {
                await _realtimeNotifier.NotifyEventsAsync(
                    partnerUserIds,
                    [RealtimeCoupleEvents.CoupleStateChanged],
                    new { coupleId = response.ActiveCoupleId.Value, userId },
                    CancellationToken.None);
            }
        }

        return ApplicationResult<CurrentProfileResponse>.Success(response);
    }

    public async Task<ApplicationResult<AuraIdResponse>> RegenerateAuraIdAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        var allowUserRegenerate = _appSettingReader is not null
            ? await _appSettingReader.GetBoolAsync(
                AppSettingKeys.AuthAuraIdAllowUserRegenerate,
                _authOptions.AuraIdAllowUserRegenerate,
                cancellationToken)
            : _authOptions.AuraIdAllowUserRegenerate;

        if (!allowUserRegenerate)
        {
            return ApplicationResult<AuraIdResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.ProfileAuraIdRegenerateBlocked,
                "Aura ID regeneration is disabled.");
        }

        var profileResult = await EnsureProfileAsync(userId, cancellationToken);
        if (!profileResult.IsSuccess || profileResult.Value is null)
        {
            return ApplicationResult<AuraIdResponse>.Failure(
                profileResult.Status,
                profileResult.Error?.Code ?? ErrorCodes.ProfileNotFound,
                profileResult.Error?.Message ?? "Profile was not found.");
        }

        var profile = profileResult.Value;
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var hasPendingInvitation = await _dbContext.CoupleInvitations.AnyAsync(
            invitation => invitation.Status == CoupleInvitationStatus.Pending
                && invitation.ExpiresAt > now
                && (invitation.SenderUserId == userId
                    || invitation.ReceiverUserId == userId
                    || invitation.ReceiverAuraId == profile.AuraId),
            cancellationToken);

        if (hasPendingInvitation)
        {
            return ApplicationResult<AuraIdResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.ProfileAuraIdRegenerateBlocked,
                "Aura ID cannot be regenerated while there is a pending invitation.");
        }

        var auraId = await _auraIdGenerator.GenerateUniqueAuraIdAsync(cancellationToken);
        if (auraId is null)
        {
            return ApplicationResult<AuraIdResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.ProfileAuraIdAlreadyExists,
                "Could not generate a unique Aura ID.");
        }

        profile.RegenerateAuraId(auraId, _timeProvider.GetUtcNow().UtcDateTime);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return ApplicationResult<AuraIdResponse>.Success(new AuraIdResponse(profile.AuraId));
    }

    public async Task<ApplicationResult<AuraLookupResponse>> LookupByAuraIdAsync(
        Guid currentUserId,
        string auraId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(auraId))
        {
            return ApplicationResult<AuraLookupResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "Aura ID is required.",
                "auraId");
        }

        if (auraId.Trim().Length > 64)
        {
            return ApplicationResult<AuraLookupResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationMaxLength,
                "Aura ID cannot exceed 64 characters.",
                "auraId");
        }

        var caller = await _dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == currentUserId && !u.IsDeleted)
            .Select(u => new { u.Status })
            .SingleOrDefaultAsync(cancellationToken);

        if (caller is null)
        {
            return ApplicationResult<AuraLookupResponse>.Failure(
                ApplicationResultStatus.Unauthorized,
                ErrorCodes.AuthUserDeleted,
                "User was not found.");
        }

        if (caller.Status != UserStatus.Active)
        {
            return ApplicationResult<AuraLookupResponse>.Failure(
                ApplicationResultStatus.Unauthorized,
                ErrorCodes.AuthUserLocked,
                "User is locked.");
        }

        var normalizedAuraId = NormalizeAuraId(auraId);
        var result = await (
            from profile in _dbContext.UserProfiles.AsNoTracking()
            join user in _dbContext.Users.AsNoTracking() on profile.UserId equals user.Id
            join file in _dbContext.Files.AsNoTracking() on profile.AvatarFileId equals file.Id into avatarJoin
            from avatar in avatarJoin.DefaultIfEmpty()
            where profile.AuraId == normalizedAuraId
                && !user.IsDeleted
                && user.Status == UserStatus.Active
            select new AuraLookupResponse(
                profile.AuraId,
                profile.DisplayName,
                avatar == null || avatar.IsDeleted || avatar.Purpose != (byte)FilePurpose.Avatar || avatar.OwnerUserId != profile.UserId
                    ? null
                    : $"/api/files/{avatar.Id}/content"))
            .SingleOrDefaultAsync(cancellationToken);

        if (result is null)
        {
            return ApplicationResult<AuraLookupResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.ProfileAuraIdNotFound,
                "Aura ID was not found.",
                "auraId");
        }

        return ApplicationResult<AuraLookupResponse>.Success(result);
    }

    private async Task<ApplicationResult<UserProfile>> EnsureProfileAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        var profile = await _dbContext.UserProfiles
            .SingleOrDefaultAsync(candidate => candidate.UserId == userId, cancellationToken);

        if (profile is not null)
        {
            return ApplicationResult<UserProfile>.Success(profile);
        }

        var user = await _dbContext.Users.SingleOrDefaultAsync(
            candidate => candidate.Id == userId && !candidate.IsDeleted,
            cancellationToken);

        if (user is null)
        {
            return ApplicationResult<UserProfile>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.UserNotFound,
                "User was not found.");
        }

        var auraId = await _auraIdGenerator.GenerateUniqueAuraIdAsync(cancellationToken);
        if (auraId is null)
        {
            return ApplicationResult<UserProfile>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.ProfileAuraIdAlreadyExists,
                "Could not generate a unique Aura ID.");
        }

        profile = UserProfile.Create(user.Id, user.UserName, auraId, _timeProvider.GetUtcNow().UtcDateTime);
        _dbContext.UserProfiles.Add(profile);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return ApplicationResult<UserProfile>.Success(profile);
    }

    private async Task<CurrentProfileResponse> BuildCurrentProfileResponseAsync(
        UserProfile profile,
        CancellationToken cancellationToken)
    {
        var result = await (
            from user in _dbContext.Users.AsNoTracking()
            join avatarFile in _dbContext.Files.AsNoTracking() on profile.AvatarFileId equals avatarFile.Id into avatarJoin
            from avatar in avatarJoin.DefaultIfEmpty()
            where user.Id == profile.UserId
            select new
            {
                user.Id,
                user.Email,
                user.UserName,
                user.Status,
                AvatarUrl = avatar == null || avatar.IsDeleted || avatar.Purpose != (byte)FilePurpose.Avatar || avatar.OwnerUserId != profile.UserId
                    ? null
                    : $"/api/files/{avatar.Id}/content"
            })
            .SingleAsync(cancellationToken);

        var activeCoupleId = await (
            from member in _dbContext.CoupleMembers.AsNoTracking()
            join couple in _dbContext.Couples.AsNoTracking() on member.CoupleId equals couple.Id
            where member.UserId == profile.UserId
                && member.Status == CoupleMemberStatus.Active
                && couple.Status == CoupleStatus.Active
                && !couple.IsDeleted
            select (Guid?)couple.Id)
            .SingleOrDefaultAsync(cancellationToken);

        return new CurrentProfileResponse(
            result.Id,
            result.Email,
            result.UserName,
            profile.DisplayName,
            profile.Bio,
            profile.BirthDate,
            profile.Gender,
            profile.AvatarFileId,
            result.AvatarUrl,
            profile.AuraId,
            result.Status.ToString(),
            activeCoupleId);
    }

    private ApplicationError? ValidateUpdateRequest(UpdateProfileRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.DisplayName))
        {
            return new ApplicationError(
                ErrorCodes.ValidationRequired,
                "Display name is required.",
                nameof(UpdateProfileRequest.DisplayName));
        }

        if (request.DisplayName.Trim().Length > 120)
        {
            return new ApplicationError(
                ErrorCodes.ValidationMaxLength,
                "Display name cannot exceed 120 characters.",
                nameof(UpdateProfileRequest.DisplayName));
        }

        if (!string.IsNullOrWhiteSpace(request.Bio) && request.Bio.Trim().Length > 500)
        {
            return new ApplicationError(
                ErrorCodes.ValidationMaxLength,
                "Bio cannot exceed 500 characters.",
                nameof(UpdateProfileRequest.Bio));
        }

        if (request.BirthDate.HasValue)
        {
            var todayUtc = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
            if (request.BirthDate.Value > todayUtc)
            {
                return new ApplicationError(
                    ErrorCodes.ValidationOutOfRange,
                    "Birth date cannot be in the future.",
                    nameof(UpdateProfileRequest.BirthDate));
            }
        }

        if (request.Gender is not null and not (1 or 2 or 3))
        {
            return new ApplicationError(
                ErrorCodes.ValidationOutOfRange,
                "Gender must be 1, 2, or 3.",
                nameof(UpdateProfileRequest.Gender));
        }

        return null;
    }

    private static string NormalizeAuraId(string auraId)
    {
        return auraId.Trim().ToUpperInvariant();
    }

    private static string? NormalizeOptional(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
