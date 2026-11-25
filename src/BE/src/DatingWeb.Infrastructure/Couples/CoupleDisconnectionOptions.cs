namespace DatingWeb.Infrastructure.Couples;

public sealed class CoupleDisconnectionOptions
{
    public const string SectionName = "CoupleDisconnection";

    public int MinReasonLength { get; init; } = 10;
    public int MaxReasonLength { get; init; } = 1000;
    public int PartnerResponseHours { get; init; } = 72;
    public int RequestExpiryDays { get; init; } = 7;
    public int AdminRejectCooldownDays { get; init; } = 7;
}
