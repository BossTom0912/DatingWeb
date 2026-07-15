namespace DatingWeb.Infrastructure.Couples;

public sealed class CoupleDisconnectionOptions
{
    public const string SectionName = "CoupleDisconnection";

    public int MinReasonLength { get; init; }
    public int MaxReasonLength { get; init; }
    public int PartnerResponseHours { get; init; }
}
