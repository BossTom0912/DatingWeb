using DatingWeb.Contracts.Common;

namespace DatingWeb.Contracts.CoupleInvitations;

public sealed class CoupleInvitationQuery : PagedQuery
{
    public string? Box { get; init; } = CoupleInvitationBox.Inbox;
    public string? Status { get; init; }
}
