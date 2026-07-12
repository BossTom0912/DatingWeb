namespace DatingWeb.Contracts.CoupleInvitations;

public sealed record SendCoupleInvitationRequest(
    string ReceiverAuraId,
    string? Message);
