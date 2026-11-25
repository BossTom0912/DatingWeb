namespace DatingWeb.Contracts.Couples;

public sealed record CreateCoupleDisconnectionRequest(string Reason);

public sealed record RespondToCoupleDisconnectionRequest(bool Approve, string Reason);

public sealed record ReviewCoupleDisconnectionRequestByAdmin(bool Approve, string Reason);

public sealed record CoupleDisconnectionRequestResponse(
    Guid Id,
    Guid CoupleId,
    Guid RequestedByUserId,
    string RequestedByDisplayName,
    string RequestReason,
    Guid? RespondedByUserId,
    string? PartnerReason,
    Guid? AdminReviewedByUserId,
    string? AdminDecisionReason,
    string Status,
    DateTime CreatedAt,
    DateTime? RespondedAt,
    DateTime? AdminReviewedAt,
    DateTime? PartnerDeadlineAt = null,
    DateTime? ExpiresAt = null,
    bool CanWithdraw = false,
    bool CanEscalate = false,
    string? RowVersion = null);
