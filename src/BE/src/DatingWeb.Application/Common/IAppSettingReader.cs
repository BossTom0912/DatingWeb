namespace DatingWeb.Application.Common;

public static class AppSettingKeys
{
    public const string InvitationExpiryDays = "Invitation.ExpiryDays";
    public const string MemoryMaxImagesPerMemory = "Memory.MaxImagesPerMemory";
    public const string FileMaxUploadSizeMb = "File.MaxUploadSizeMb";
    public const string AuthRefreshTokenDays = "Auth.RefreshTokenDays";
    public const string AuthAuraIdAllowUserRegenerate = "Auth.AuraIdAllowUserRegenerate";
    public const string CoupleDisconnectionPartnerResponseHours = "CoupleDisconnection.PartnerResponseHours";
    public const string CoupleDisconnectionRequestExpiryDays = "CoupleDisconnection.RequestExpiryDays";
    public const string CoupleDisconnectionAdminRejectCooldownDays = "CoupleDisconnection.AdminRejectCooldownDays";
    public const string PiggyBankAllowOverTargetContribution = "PiggyBank.AllowOverTargetContribution";
    public const string PiggyBankAllowCompletedGoalTransaction = "PiggyBank.AllowCompletedGoalTransaction";
    public const string DashboardUpcomingMilestoneWindowDays = "Dashboard.UpcomingMilestoneWindowDays";
    public const string DashboardMaxUpcomingMilestones = "Dashboard.MaxUpcomingMilestones";
}

public interface IAppSettingReader
{
    Task<int> GetIntAsync(
        string key,
        int fallback,
        int? min = null,
        int? max = null,
        CancellationToken cancellationToken = default);

    Task<bool> GetBoolAsync(
        string key,
        bool fallback,
        CancellationToken cancellationToken = default);

    Task<string> GetStringAsync(
        string key,
        string fallback,
        CancellationToken cancellationToken = default);

    void InvalidateKey(string key);
}
