using DatingWeb.Application.Common;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using Xunit;

namespace DatingWeb.UnitTests;

public class CoupleAccessGuardTests
{
    [Fact]
    public async Task CheckAccess_ActiveMember_ActiveCouple_Read_ReturnsSuccess()
    {
        using var dbContext = TestDbContextFactory.Create(nameof(CheckAccess_ActiveMember_ActiveCouple_Read_ReturnsSuccess));
        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();
        var coupleId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        var couple = Couple.Create(DateOnly.FromDateTime(now), now);
        typeof(Couple).GetProperty(nameof(Couple.Id))!.SetValue(couple, coupleId);
        dbContext.Couples.Add(couple);

        var memberA = CoupleMember.Create(coupleId, userA, CoupleMemberRole.Owner, now);
        var memberB = CoupleMember.Create(coupleId, userB, CoupleMemberRole.Partner, now);
        dbContext.CoupleMembers.AddRange(memberA, memberB);
        await dbContext.SaveChangesAsync();

        var guard = new CoupleAccessGuard(dbContext);

        var result = await guard.CheckAccessAsync(userA, null, CoupleAccessType.Read);

        Assert.True(result.IsSuccess);
        Assert.Equal(coupleId, result.CoupleId);
        Assert.Equal(userB, result.PartnerUserId);
        Assert.False(result.IsFormerMember);
    }

    [Fact]
    public async Task CheckAccess_ActiveMember_ActiveCouple_Write_ReturnsSuccess()
    {
        using var dbContext = TestDbContextFactory.Create(nameof(CheckAccess_ActiveMember_ActiveCouple_Write_ReturnsSuccess));
        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();
        var coupleId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        var couple = Couple.Create(DateOnly.FromDateTime(now), now);
        typeof(Couple).GetProperty(nameof(Couple.Id))!.SetValue(couple, coupleId);
        dbContext.Couples.Add(couple);

        var memberA = CoupleMember.Create(coupleId, userA, CoupleMemberRole.Owner, now);
        var memberB = CoupleMember.Create(coupleId, userB, CoupleMemberRole.Partner, now);
        dbContext.CoupleMembers.AddRange(memberA, memberB);
        await dbContext.SaveChangesAsync();

        var guard = new CoupleAccessGuard(dbContext);

        var result = await guard.CheckAccessAsync(userA, coupleId, CoupleAccessType.Write);

        Assert.True(result.IsSuccess);
        Assert.Equal(coupleId, result.CoupleId);
        Assert.False(result.IsFormerMember);
    }

    [Fact]
    public async Task CheckAccess_FormerMember_DisconnectedCouple_Read_ReturnsSuccessWithFormerFlag()
    {
        using var dbContext = TestDbContextFactory.Create(nameof(CheckAccess_FormerMember_DisconnectedCouple_Read_ReturnsSuccessWithFormerFlag));
        var userA = Guid.NewGuid();
        var userB = Guid.NewGuid();
        var coupleId = Guid.NewGuid();
        var past = DateTime.UtcNow.AddDays(-100);
        var disconnectedAt = DateTime.UtcNow.AddDays(-10);

        var couple = Couple.Create(DateOnly.FromDateTime(past), past);
        typeof(Couple).GetProperty(nameof(Couple.Id))!.SetValue(couple, coupleId);
        couple.Disconnect(disconnectedAt);
        dbContext.Couples.Add(couple);

        var memberA = CoupleMember.Create(coupleId, userA, CoupleMemberRole.Owner, past);
        memberA.Leave(disconnectedAt);
        var memberB = CoupleMember.Create(coupleId, userB, CoupleMemberRole.Partner, past);
        memberB.Leave(disconnectedAt);
        dbContext.CoupleMembers.AddRange(memberA, memberB);
        await dbContext.SaveChangesAsync();

        var guard = new CoupleAccessGuard(dbContext);

        var result = await guard.CheckAccessAsync(userA, coupleId, CoupleAccessType.Read);

        Assert.True(result.IsSuccess);
        Assert.Equal(coupleId, result.CoupleId);
        Assert.True(result.IsFormerMember);
    }

    [Fact]
    public async Task CheckAccess_FormerMember_DisconnectedCouple_Write_Returns409Conflict()
    {
        using var dbContext = TestDbContextFactory.Create(nameof(CheckAccess_FormerMember_DisconnectedCouple_Write_Returns409Conflict));
        var userA = Guid.NewGuid();
        var coupleId = Guid.NewGuid();
        var past = DateTime.UtcNow.AddDays(-100);
        var disconnectedAt = DateTime.UtcNow.AddDays(-10);

        var couple = Couple.Create(DateOnly.FromDateTime(past), past);
        typeof(Couple).GetProperty(nameof(Couple.Id))!.SetValue(couple, coupleId);
        couple.Disconnect(disconnectedAt);
        dbContext.Couples.Add(couple);

        var memberA = CoupleMember.Create(coupleId, userA, CoupleMemberRole.Owner, past);
        memberA.Leave(disconnectedAt);
        dbContext.CoupleMembers.Add(memberA);
        await dbContext.SaveChangesAsync();

        var guard = new CoupleAccessGuard(dbContext);

        var result = await guard.CheckAccessAsync(userA, coupleId, CoupleAccessType.Write);

        Assert.False(result.IsSuccess);
        Assert.Equal(ApplicationResultStatus.Conflict, result.ErrorStatus);
        Assert.Equal(ErrorCodes.CoupleDisconnectedReadonly, result.ErrorCode);
    }

    [Fact]
    public async Task CheckAccess_Outsider_Read_Returns404NotFound_ForBolaProtection()
    {
        using var dbContext = TestDbContextFactory.Create(nameof(CheckAccess_Outsider_Read_Returns404NotFound_ForBolaProtection));
        var outsider = Guid.NewGuid();
        var coupleId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        var couple = Couple.Create(DateOnly.FromDateTime(now), now);
        typeof(Couple).GetProperty(nameof(Couple.Id))!.SetValue(couple, coupleId);
        dbContext.Couples.Add(couple);
        await dbContext.SaveChangesAsync();

        var guard = new CoupleAccessGuard(dbContext);

        // Outsider attempts to read coupleId: must return 404, not 403, to prevent ID probing
        var result = await guard.CheckAccessAsync(outsider, coupleId, CoupleAccessType.Read);

        Assert.False(result.IsSuccess);
        Assert.Equal(ApplicationResultStatus.NotFound, result.ErrorStatus);
        Assert.Equal(ErrorCodes.CoupleNotFound, result.ErrorCode);
    }

    [Fact]
    public async Task CheckAccess_NoActiveCouple_ReadWithNullCoupleId_Returns404NotFound()
    {
        using var dbContext = TestDbContextFactory.Create(nameof(CheckAccess_NoActiveCouple_ReadWithNullCoupleId_Returns404NotFound));
        var singleUser = Guid.NewGuid();
        var guard = new CoupleAccessGuard(dbContext);

        var result = await guard.CheckAccessAsync(singleUser, null, CoupleAccessType.Read);

        Assert.False(result.IsSuccess);
        Assert.Equal(ApplicationResultStatus.NotFound, result.ErrorStatus);
        Assert.Equal(ErrorCodes.CoupleNotFound, result.ErrorCode);
    }
}
