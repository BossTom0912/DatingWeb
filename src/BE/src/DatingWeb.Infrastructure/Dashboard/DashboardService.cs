using DatingWeb.Application.Common;
using DatingWeb.Application.Couples;
using DatingWeb.Application.Dashboard;
using DatingWeb.Application.Files;
using DatingWeb.Contracts.Dashboard;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DatingWeb.Infrastructure.Dashboard;

public sealed class DashboardService : IDashboardService
{
    private readonly DatingWebDbContext _dbContext;
    private readonly IDaysTogetherCalculator _daysTogetherCalculator;
    private readonly DashboardOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly IAppSettingReader? _appSettingReader;

    public DashboardService(
        DatingWebDbContext dbContext,
        IDaysTogetherCalculator daysTogetherCalculator,
        IOptions<DashboardOptions> options,
        TimeProvider timeProvider,
        IAppSettingReader? appSettingReader = null)
    {
        _dbContext = dbContext;
        _daysTogetherCalculator = daysTogetherCalculator;
        _options = options.Value;
        _timeProvider = timeProvider;
        _appSettingReader = appSettingReader;
    }

    public async Task<ApplicationResult<DashboardResponse>> GetDashboardAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        var userExists = await _dbContext.Users
            .AsNoTracking()
            .AnyAsync(user => user.Id == userId && !user.IsDeleted, cancellationToken);

        if (!userExists)
        {
            return ApplicationResult<DashboardResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.UserNotFound,
                "User was not found.");
        }

        var activeCouple = await (
            from member in _dbContext.CoupleMembers.AsNoTracking()
            join couple in _dbContext.Couples.AsNoTracking() on member.CoupleId equals couple.Id
            where member.UserId == userId
                && member.Status == CoupleMemberStatus.Active
                && couple.Status == CoupleStatus.Active
                && !couple.IsDeleted
            orderby couple.CreatedAt descending, couple.Id
            select new
            {
                couple.Id,
                couple.DisplayName,
                couple.RelationshipStartDate,
                couple.Status,
                member.HeroBackgroundFileId
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (activeCouple is null)
        {
            return ApplicationResult<DashboardResponse>.Success(
                new DashboardResponse(
                    HasActiveCouple: false,
                    Couple: null,
                    Partner: null,
                    DaysTogether: 0,
                    Summaries: new DashboardSummariesResponse(0, 0, 0, 0),
                    UpcomingMilestones: Array.Empty<DashboardMilestoneResponse>()));
        }

        var utcToday = DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
        var daysTogether = _daysTogetherCalculator.CalculateDaysTogether(activeCouple.RelationshipStartDate, utcToday);

        var partnerRecord = await (
            from member in _dbContext.CoupleMembers.AsNoTracking()
            join user in _dbContext.Users.AsNoTracking() on member.UserId equals user.Id
            join profile in _dbContext.UserProfiles.AsNoTracking() on user.Id equals profile.UserId into profileJoin
            from userProfile in profileJoin.DefaultIfEmpty()
            where member.CoupleId == activeCouple.Id
                && member.Status == CoupleMemberStatus.Active
                && member.UserId != userId
                && !user.IsDeleted
            orderby member.JoinedAt, member.UserId
            select new
            {
                UserId = user.Id,
                DisplayName = userProfile != null ? userProfile.DisplayName : user.UserName,
                AvatarFileId = userProfile != null ? userProfile.AvatarFileId : (Guid?)null,
                AccountStatus = user.Status.ToString()
            })
            .FirstOrDefaultAsync(cancellationToken);

        DashboardPartnerResponse? partner = null;
        if (partnerRecord is not null)
        {
            string? avatarUrl = null;
            if (partnerRecord.AvatarFileId.HasValue)
            {
                var avatarFileId = partnerRecord.AvatarFileId.Value;
                var hasValidAvatar = await _dbContext.Files
                    .AsNoTracking()
                    .AnyAsync(
                        file => file.Id == avatarFileId
                            && !file.IsDeleted
                            && file.Purpose == (byte)FilePurpose.Avatar
                            && file.OwnerUserId == partnerRecord.UserId,
                        cancellationToken);

                if (hasValidAvatar)
                {
                    avatarUrl = $"/api/files/{avatarFileId}/content";
                }
            }

            partner = new DashboardPartnerResponse(
                partnerRecord.UserId,
                partnerRecord.DisplayName,
                avatarUrl,
                partnerRecord.AccountStatus);
        }

        var memoriesCount = await _dbContext.Memories
            .AsNoTracking()
            .CountAsync(
                memory => memory.CoupleId == activeCouple.Id
                    && !memory.IsDeleted
                    && memory.Status == MemoryStatus.Active
                    && (memory.Visibility == MemoryVisibility.CoupleOnly
                        || (memory.Visibility == MemoryVisibility.Private && memory.CreatedByUserId == userId)),
                cancellationToken);

        var datePlansCount = await _dbContext.DatePlans
            .AsNoTracking()
            .CountAsync(
                plan => plan.CoupleId == activeCouple.Id
                    && !plan.IsDeleted
                    && plan.Status != DatePlanStatus.Archived,
                cancellationToken);

        var foodItemsCount = await _dbContext.FoodItems
            .AsNoTracking()
            .CountAsync(
                item => item.CoupleId == activeCouple.Id
                    && !item.IsDeleted
                    && item.IsActive,
                cancellationToken);

        var activePiggyGoalsCount = await _dbContext.PiggyBankGoals
            .AsNoTracking()
            .CountAsync(
                goal => goal.CoupleId == activeCouple.Id
                    && !goal.IsDeleted
                    && goal.Status == PiggyBankGoalStatus.Active,
                cancellationToken);

        var upcomingWindowDays = _appSettingReader is not null
            ? await _appSettingReader.GetIntAsync(
                AppSettingKeys.DashboardUpcomingMilestoneWindowDays,
                _options.UpcomingMilestoneWindowDays,
                min: 1,
                max: 365,
                cancellationToken: cancellationToken)
            : _options.UpcomingMilestoneWindowDays;
        var maxUpcomingMilestones = _appSettingReader is not null
            ? await _appSettingReader.GetIntAsync(
                AppSettingKeys.DashboardMaxUpcomingMilestones,
                _options.MaxUpcomingMilestones,
                min: 1,
                max: 50,
                cancellationToken: cancellationToken)
            : _options.MaxUpcomingMilestones;

        var windowEnd = utcToday.AddDays(upcomingWindowDays);
        var milestoneRows = await _dbContext.CoupleMilestones
            .AsNoTracking()
            .Where(
                milestone => milestone.CoupleId == activeCouple.Id
                    && milestone.CompletedAt == null
                    && milestone.TargetDate >= utcToday
                    && milestone.TargetDate <= windowEnd)
            .OrderBy(milestone => milestone.TargetDate)
            .ThenBy(milestone => milestone.Id)
            .Take(maxUpcomingMilestones)
            .Select(milestone => new
            {
                milestone.Id,
                milestone.TemplateId,
                milestone.Title,
                milestone.TargetDate
            })
            .ToArrayAsync(cancellationToken);

        var upcomingMilestones = milestoneRows
            .Select(milestone => new DashboardMilestoneResponse(
                milestone.Id,
                milestone.TemplateId,
                milestone.Title,
                milestone.TargetDate,
                milestone.TargetDate.DayNumber - utcToday.DayNumber))
            .ToArray();

        string? heroBackgroundUrl = null;
        if (activeCouple.HeroBackgroundFileId.HasValue)
        {
            var heroFileId = activeCouple.HeroBackgroundFileId.Value;
            var hasValidHeroFile = await _dbContext.Files
                .AsNoTracking()
                .AnyAsync(
                    file => file.Id == heroFileId
                        && !file.IsDeleted
                        && file.Purpose == (byte)FilePurpose.CoupleHeroBackground,
                    cancellationToken);

            if (hasValidHeroFile)
            {
                heroBackgroundUrl = $"/api/files/{heroFileId}/content";
            }
        }

        var pendingHeroSyncRow = await (
            from req in _dbContext.CoupleHeroSyncRequests.AsNoTracking()
            join file in _dbContext.Files.AsNoTracking() on req.FileId equals file.Id
            join proposerUser in _dbContext.Users.AsNoTracking() on req.ProposedByUserId equals proposerUser.Id
            join proposerProfile in _dbContext.UserProfiles.AsNoTracking() on proposerUser.Id equals proposerProfile.UserId into profileJoin
            from proposer in profileJoin.DefaultIfEmpty()
            where req.CoupleId == activeCouple.Id
                && req.Status == CoupleHeroSyncRequestStatus.Pending
                && !file.IsDeleted
                && file.Purpose == (byte)FilePurpose.CoupleHeroBackground
            orderby req.CreatedAt descending
            select new
            {
                req.Id,
                req.ProposedByUserId,
                ProposedByDisplayName = proposer != null ? proposer.DisplayName : proposerUser.UserName,
                req.TargetUserId,
                req.FileId,
                req.Status,
                req.CreatedAt
            })
            .FirstOrDefaultAsync(cancellationToken);

        var pendingHeroSync = pendingHeroSyncRow is null
            ? null
            : new DashboardHeroSyncRequestResponse(
                pendingHeroSyncRow.Id,
                pendingHeroSyncRow.ProposedByUserId,
                pendingHeroSyncRow.ProposedByDisplayName,
                pendingHeroSyncRow.TargetUserId,
                pendingHeroSyncRow.FileId,
                $"/api/files/{pendingHeroSyncRow.FileId}/content",
                pendingHeroSyncRow.Status.ToString(),
                UtcDateTimeHelper.NormalizeUtc(pendingHeroSyncRow.CreatedAt));

        return ApplicationResult<DashboardResponse>.Success(
            new DashboardResponse(
                HasActiveCouple: true,
                Couple: new DashboardCoupleResponse(
                    activeCouple.Id,
                    activeCouple.DisplayName,
                    activeCouple.RelationshipStartDate,
                    daysTogether,
                    activeCouple.Status.ToString()),
                Partner: partner,
                DaysTogether: daysTogether,
                Summaries: new DashboardSummariesResponse(
                    memoriesCount,
                    datePlansCount,
                    foodItemsCount,
                    activePiggyGoalsCount),
                UpcomingMilestones: upcomingMilestones,
                HeroBackgroundUrl: heroBackgroundUrl,
                PendingHeroSync: pendingHeroSync));
    }
}
