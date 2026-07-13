using DatingWeb.Application.Common;
using DatingWeb.Application.Couples;
using DatingWeb.Contracts.Couples;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DatingWeb.Infrastructure.Couples;

public sealed class CoupleService : ICoupleService
{
    private readonly DatingWebDbContext _dbContext;

    public CoupleService(DatingWebDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<ApplicationResult<CurrentCoupleResponse>> GetCurrentAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        var currentCouple = await (
            from member in _dbContext.CoupleMembers.AsNoTracking()
            join couple in _dbContext.Couples.AsNoTracking() on member.CoupleId equals couple.Id
            where member.UserId == userId
                && member.Status == CoupleMemberStatus.Active
                && couple.Status == CoupleStatus.Active
                && !couple.IsDeleted
            select new
            {
                couple.Id,
                couple.DisplayName,
                couple.RelationshipStartDate,
                couple.Status
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (currentCouple is null)
        {
            return ApplicationResult<CurrentCoupleResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.CoupleNotFound,
                "No active couple was found.");
        }

        var members = await (
            from member in _dbContext.CoupleMembers.AsNoTracking()
            join profile in _dbContext.UserProfiles.AsNoTracking() on member.UserId equals profile.UserId
            join avatarFile in _dbContext.Files.AsNoTracking() on profile.AvatarFileId equals avatarFile.Id into avatarJoin
            from avatar in avatarJoin.DefaultIfEmpty()
            where member.CoupleId == currentCouple.Id && member.Status == CoupleMemberStatus.Active
            orderby member.MemberRole descending
            select new CurrentCoupleMemberResponse(
                member.UserId,
                member.Nickname ?? profile.DisplayName,
                avatar == null || avatar.IsDeleted ? null : avatar.PublicUrl,
                member.MemberRole.ToString()))
            .ToArrayAsync(cancellationToken);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var daysTogether = Math.Max(1, today.DayNumber - currentCouple.RelationshipStartDate.DayNumber + 1);

        return ApplicationResult<CurrentCoupleResponse>.Success(
            new CurrentCoupleResponse(
                currentCouple.Id,
                currentCouple.DisplayName,
                currentCouple.RelationshipStartDate,
                daysTogether,
                currentCouple.Status.ToString(),
                members));
    }
}
