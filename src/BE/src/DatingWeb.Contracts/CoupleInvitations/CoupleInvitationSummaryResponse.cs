namespace DatingWeb.Contracts.CoupleInvitations;

public sealed record CoupleInvitationSummaryResponse(
    Guid Id,
    Guid SenderUserId,
    string? SenderDisplayName,
    Guid? ReceiverUserId,
    string ReceiverAuraId,
    string? ReceiverDisplayName,
    string Status,
    DateTime ExpiresAt,
    DateTime? RespondedAt,
    DateTime CreatedAt,
    string? Message = null);
