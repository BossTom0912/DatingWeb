using DatingWeb.Application.Common;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DatingWeb.Infrastructure.Common;

public sealed class CoupleAccessGuard : ICoupleAccessGuard
{
    private readonly DatingWebDbContext _dbContext;

    public CoupleAccessGuard(DatingWebDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<CoupleAccessResult> CheckAccessAsync(
        Guid userId,
        Guid? coupleId,
        CoupleAccessType accessType,
        CancellationToken cancellationToken = default)
    {
        if (accessType == CoupleAccessType.Read)
        {
            return await CheckReadAccessAsync(userId, coupleId, cancellationToken);
        }

        return await CheckWriteAccessAsync(userId, coupleId, cancellationToken);
    }

    private async Task<CoupleAccessResult> CheckReadAccessAsync(
        Guid userId,
        Guid? coupleId,
        CancellationToken cancellationToken)
    {
        if (coupleId == null)
        {
            var activeMember = await _dbContext.CoupleMembers
                .AsNoTracking()
                .FirstOrDefaultAsync(m => m.UserId == userId && m.Status == CoupleMemberStatus.Active, cancellationToken);

            if (activeMember == null)
            {
                return CoupleAccessResult.NotFound("Active couple not found.");
            }

            var activeCouple = await _dbContext.Couples
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == activeMember.CoupleId && !c.IsDeleted, cancellationToken);

            if (activeCouple == null || activeCouple.Status != CoupleStatus.Active)
            {
                return CoupleAccessResult.NotFound("Active couple not found.");
            }

            var partnerId = await _dbContext.CoupleMembers
                .AsNoTracking()
                .Where(m => m.CoupleId == activeCouple.Id && m.UserId != userId && m.Status == CoupleMemberStatus.Active)
                .Select(m => (Guid?)m.UserId)
                .FirstOrDefaultAsync(cancellationToken);

            return CoupleAccessResult.Success(activeCouple.Id, partnerId, isFormerMember: false);
        }

        // Reading historical or specific couple data
        var couple = await _dbContext.Couples
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == coupleId.Value && !c.IsDeleted, cancellationToken);

        if (couple == null)
        {
            return CoupleAccessResult.NotFound("Couple not found.");
        }

        var member = await _dbContext.CoupleMembers
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.CoupleId == coupleId.Value && m.UserId == userId, cancellationToken);

        if (member == null)
        {
            // BOLA protection: outsider querying couple returns 404, not 403
            return CoupleAccessResult.NotFound("Couple not found.");
        }

        bool isFormer = member.Status != CoupleMemberStatus.Active || couple.Status != CoupleStatus.Active;

        var partner = await _dbContext.CoupleMembers
            .AsNoTracking()
            .Where(m => m.CoupleId == coupleId.Value && m.UserId != userId)
            .Select(m => (Guid?)m.UserId)
            .FirstOrDefaultAsync(cancellationToken);

        return CoupleAccessResult.Success(couple.Id, partner, isFormerMember: isFormer);
    }

    private async Task<CoupleAccessResult> CheckWriteAccessAsync(
        Guid userId,
        Guid? coupleId,
        CancellationToken cancellationToken)
    {
        if (coupleId == null)
        {
            var activeMember = await _dbContext.CoupleMembers
                .AsNoTracking()
                .FirstOrDefaultAsync(m => m.UserId == userId && m.Status == CoupleMemberStatus.Active, cancellationToken);

            if (activeMember == null)
            {
                return CoupleAccessResult.NotFound("Active couple not found.");
            }

            var activeCouple = await _dbContext.Couples
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == activeMember.CoupleId && !c.IsDeleted, cancellationToken);

            if (activeCouple == null || activeCouple.Status != CoupleStatus.Active)
            {
                return CoupleAccessResult.NotFound("Active couple not found.");
            }

            var partnerId = await _dbContext.CoupleMembers
                .AsNoTracking()
                .Where(m => m.CoupleId == activeCouple.Id && m.UserId != userId && m.Status == CoupleMemberStatus.Active)
                .Select(m => (Guid?)m.UserId)
                .FirstOrDefaultAsync(cancellationToken);

            return CoupleAccessResult.Success(activeCouple.Id, partnerId, isFormerMember: false);
        }

        var couple = await _dbContext.Couples
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == coupleId.Value && !c.IsDeleted, cancellationToken);

        if (couple == null)
        {
            return CoupleAccessResult.NotFound("Couple not found.");
        }

        var member = await _dbContext.CoupleMembers
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.CoupleId == coupleId.Value && m.UserId == userId, cancellationToken);

        if (member == null)
        {
            return CoupleAccessResult.NotFound("Couple not found.");
        }

        if (couple.Status == CoupleStatus.Disconnected || member.Status != CoupleMemberStatus.Active)
        {
            return CoupleAccessResult.Conflict(
                ErrorCodes.CoupleDisconnectedReadonly,
                "Couple is disconnected, cannot perform write mutations.");
        }

        if (couple.Status != CoupleStatus.Active)
        {
            return CoupleAccessResult.Conflict(
                ErrorCodes.CoupleNotActive,
                "Couple is not active.");
        }

        var partner = await _dbContext.CoupleMembers
            .AsNoTracking()
            .Where(m => m.CoupleId == coupleId.Value && m.UserId != userId && m.Status == CoupleMemberStatus.Active)
            .Select(m => (Guid?)m.UserId)
            .FirstOrDefaultAsync(cancellationToken);

        return CoupleAccessResult.Success(couple.Id, partner, isFormerMember: false);
    }
}
