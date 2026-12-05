using DatingWeb.Contracts.Dashboard;

namespace DatingWeb.Contracts.Couples;

public sealed record SetCoupleHeroBackgroundRequest(Guid FileId);

public sealed record RespondCoupleHeroBackgroundSyncRequest(bool Approve);

public sealed record CoupleHeroBackgroundStateResponse(
    string? HeroBackgroundUrl,
    DashboardHeroSyncRequestResponse? PendingHeroSync);
