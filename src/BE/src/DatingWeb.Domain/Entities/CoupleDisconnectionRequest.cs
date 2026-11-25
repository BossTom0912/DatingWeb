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
    public bool IsOpen { get; private set; } = true;
    public DateTime CreatedAt { get; private set; }
    public DateTime? RespondedAt { get; private set; }
    public DateTime? AdminReviewedAt { get; private set; }
    public DateTime? PartnerDeadlineAt { get; private set; }
    public DateTime? ExpiresAt { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public bool IsUnresolved => Status is CoupleDisconnectionRequestStatus.PendingPartnerApproval
        or CoupleDisconnectionRequestStatus.PartnerRejected
        or CoupleDisconnectionRequestStatus.PendingAdminReview;

    public static CoupleDisconnectionRequest Create(
        Guid coupleId,
        Guid requestedByUserId,
        string requestReason,
        DateTime createdAt,
        DateTime partnerDeadlineAt,
        DateTime expiresAt)
    {
        return new CoupleDisconnectionRequest
        {
            Id = Guid.NewGuid(),
            CoupleId = coupleId,
            RequestedByUserId = requestedByUserId,
            RequestReason = requestReason,
            Status = CoupleDisconnectionRequestStatus.PendingPartnerApproval,
            IsOpen = true,
            CreatedAt = createdAt,
            PartnerDeadlineAt = partnerDeadlineAt,
            ExpiresAt = expiresAt
        };
    }

    public static CoupleDisconnectionRequest Create(Guid coupleId, Guid requestedByUserId, string requestReason, DateTime createdAt)
    {
        return Create(coupleId, requestedByUserId, requestReason, createdAt, createdAt.AddHours(72), createdAt.AddDays(7));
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
        if (approve)
        {
            Status = CoupleDisconnectionRequestStatus.PartnerApproved;
            IsOpen = false;
        }
        else
        {
            Status = CoupleDisconnectionRequestStatus.PartnerRejected;
            IsOpen = true;
            // ExpiresAt remains the original 7-day snapshot
        }
    }

    public void EscalateToAdmin()
    {
        if (Status is not CoupleDisconnectionRequestStatus.PartnerRejected and not CoupleDisconnectionRequestStatus.PendingPartnerApproval)
        {
            throw new InvalidOperationException("Only a pending or partner-rejected couple disconnection request can be escalated.");
        }

        Status = CoupleDisconnectionRequestStatus.PendingAdminReview;
        IsOpen = true;
        ExpiresAt = null; // Admin reviews do not expire
    }

    public void Withdraw(DateTime withdrawnAt)
    {
        if (!IsUnresolved)
        {
            throw new InvalidOperationException("Only an unresolved couple disconnection request can be withdrawn.");
        }

        Status = CoupleDisconnectionRequestStatus.Withdrawn;
        IsOpen = false;
        RespondedAt ??= withdrawnAt;
    }

    public void Expire(DateTime expiredAt)
    {
        if (Status is not CoupleDisconnectionRequestStatus.PendingPartnerApproval and not CoupleDisconnectionRequestStatus.PartnerRejected)
        {
            throw new InvalidOperationException("Only a pending partner approval or partner rejected request can expire.");
        }

        Status = CoupleDisconnectionRequestStatus.Expired;
        IsOpen = false;
        RespondedAt ??= expiredAt;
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
        IsOpen = false;
        Status = approve
            ? CoupleDisconnectionRequestStatus.AdminApproved
            : CoupleDisconnectionRequestStatus.AdminRejected;
    }
}
