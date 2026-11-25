namespace DatingWeb.Application.Common;

public enum CoupleAccessType
{
    Read = 1,
    Write = 2
}

public sealed record CoupleAccessResult(
    bool IsSuccess,
    Guid? CoupleId,
    Guid? PartnerUserId,
    bool IsFormerMember,
    ApplicationResultStatus? ErrorStatus,
    string? ErrorCode,
    string? ErrorMessage)
{
    public static CoupleAccessResult Success(Guid coupleId, Guid? partnerUserId, bool isFormerMember = false) =>
        new(true, coupleId, partnerUserId, isFormerMember, null, null, null);

    public static CoupleAccessResult NotFound(string message = "Couple not found.") =>
        new(false, null, null, false, ApplicationResultStatus.NotFound, ErrorCodes.CoupleNotFound, message);

    public static CoupleAccessResult Forbidden(string code = ErrorCodes.CommonForbidden, string message = "Access denied.") =>
        new(false, null, null, false, ApplicationResultStatus.Forbidden, code, message);

    public static CoupleAccessResult Conflict(string code, string message) =>
        new(false, null, null, false, ApplicationResultStatus.Conflict, code, message);
}

public interface ICoupleAccessGuard
{
    Task<CoupleAccessResult> CheckAccessAsync(
        Guid userId,
        Guid? coupleId,
        CoupleAccessType accessType,
        CancellationToken cancellationToken = default);
}
