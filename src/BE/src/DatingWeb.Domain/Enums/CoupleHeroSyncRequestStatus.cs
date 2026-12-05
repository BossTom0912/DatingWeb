namespace DatingWeb.Domain.Enums;

/// <summary>
/// Approval status of a couple Home hero background sync proposal sent to the partner.
/// </summary>
public enum CoupleHeroSyncRequestStatus : byte
{
    Pending = 1,
    Accepted = 2,
    Declined = 3,
    Superseded = 4
}
