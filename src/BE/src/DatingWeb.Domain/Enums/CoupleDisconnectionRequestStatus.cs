namespace DatingWeb.Domain.Enums;

public enum CoupleDisconnectionRequestStatus : byte
{
    PendingPartnerApproval = 1,
    PartnerApproved = 2,
    PartnerRejected = 3,
    PendingAdminReview = 4,
    AdminApproved = 5,
    AdminRejected = 6,
    Withdrawn = 7,
    Expired = 8
}
