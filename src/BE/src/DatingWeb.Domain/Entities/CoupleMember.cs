using DatingWeb.Domain.Common;
using DatingWeb.Domain.Enums;

namespace DatingWeb.Domain.Entities;

public sealed class CoupleMember : Entity
{
    public Guid CoupleId { get; private set; }
    public Guid UserId { get; private set; }
    public CoupleMemberRole MemberRole { get; private set; } = CoupleMemberRole.Partner;
    public CoupleMemberStatus Status { get; private set; } = CoupleMemberStatus.Active;
    public string? Nickname { get; private set; }
    public Guid? HeroBackgroundFileId { get; private set; }
    public DateTime JoinedAt { get; private set; }
    public DateTime? LeftAt { get; private set; }

    public void SetHeroBackgroundFile(Guid? fileId)
    {
        HeroBackgroundFileId = fileId;
    }

    public static CoupleMember Create(
        Guid coupleId,
        Guid userId,
        CoupleMemberRole memberRole,
        DateTime joinedAt)
    {
        return new CoupleMember
        {
            Id = Guid.NewGuid(),
            CoupleId = coupleId,
            UserId = userId,
            MemberRole = memberRole,
            Status = CoupleMemberStatus.Active,
            JoinedAt = joinedAt
        };
    }

    public void Leave(DateTime leftAt)
    {
        if (Status != CoupleMemberStatus.Active)
        {
            return;
        }

        Status = CoupleMemberStatus.Left;
        LeftAt = leftAt;
    }
}
