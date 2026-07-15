using DatingWeb.Domain.Common;
using DatingWeb.Domain.Enums;

namespace DatingWeb.Domain.Entities;

public sealed class CoupleDisconnectionRequest : Entity
{
    public Guid CoupleId { get; private set; }
    public Guid RequestedByUserId { get; private set; }
    public string RequestReason { get; private set; } = string.Empty;
    public Guid? RespondedByUserId { get; private set; }
    public string? PartnerReason { get; private set; }
    public Guid? AdminReviewedByUserId { get; private set; }
    public string? AdminDecisionReason { get; private set; }
    public CoupleDisconnectionRequestStatus Status { get; private set; } = CoupleDisconnectionRequestStatus.PendingPartnerApproval;
    public DateTime CreatedAt { get; private set; }
    public DateTime? RespondedAt { get; private set; }
    public DateTime? AdminReviewedAt { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public static CoupleDisconnectionRequest Create(Guid coupleId, Guid requestedByUserId, string requestReason, DateTime createdAt)
    {
        return new CoupleDisconnectionRequest
        {
            Id = Guid.NewGuid(),
            CoupleId = coupleId,
            RequestedByUserId = requestedByUserId,
            RequestReason = requestReason,
            Status = CoupleDisconnectionRequestStatus.PendingPartnerApproval,
            CreatedAt = createdAt
        };
    }

    public void Respond(Guid respondedByUserId, string reason, bool approve, DateTime respondedAt)
    {
        if (Status != CoupleDisconnectionRequestStatus.PendingPartnerApproval)
        {
            throw new InvalidOperationException("Only a pending couple disconnection request can be answered.");
        }

        RespondedByUserId = respondedByUserId;
        PartnerReason = reason;
        RespondedAt = respondedAt;
        Status = approve
            ? CoupleDisconnectionRequestStatus.PartnerApproved
            : CoupleDisconnectionRequestStatus.PartnerRejected;
    }

    public void EscalateToAdmin()
    {
        if (Status is not CoupleDisconnectionRequestStatus.PartnerRejected and not CoupleDisconnectionRequestStatus.PendingPartnerApproval)
        {
            throw new InvalidOperationException("Only a pending or partner-rejected couple disconnection request can be escalated.");
        }

        Status = CoupleDisconnectionRequestStatus.PendingAdminReview;
    }

    public void ReviewByAdmin(Guid adminUserId, string reason, bool approve, DateTime reviewedAt)
    {
        if (Status != CoupleDisconnectionRequestStatus.PendingAdminReview)
        {
            throw new InvalidOperationException("Only an admin-review couple disconnection request can be decided.");
        }

        AdminReviewedByUserId = adminUserId;
        AdminDecisionReason = reason;
        AdminReviewedAt = reviewedAt;
        Status = approve
            ? CoupleDisconnectionRequestStatus.AdminApproved
            : CoupleDisconnectionRequestStatus.AdminRejected;
    }
}
