using DatingWeb.Domain.Common;
using DatingWeb.Domain.Enums;

namespace DatingWeb.Domain.Entities;

public sealed class CoupleSetting : Entity
{
    public Guid CoupleId { get; private set; }
    public bool AllowPartnerEditMemory { get; private set; } = true;
    public bool AllowPartnerEditDatePlan { get; private set; } = true;
    public CouplePrivacyLevel PrivacyLevel { get; private set; } = CouplePrivacyLevel.CoupleOnly;
    public DateTime? UpdatedAt { get; private set; }

    public static CoupleSetting Create(Guid coupleId)
    {
        return new CoupleSetting
        {
            Id = Guid.NewGuid(),
            CoupleId = coupleId,
            AllowPartnerEditMemory = true,
            AllowPartnerEditDatePlan = true,
            PrivacyLevel = CouplePrivacyLevel.CoupleOnly
        };
    }
}
