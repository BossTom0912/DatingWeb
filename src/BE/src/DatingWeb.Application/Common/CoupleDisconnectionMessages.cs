namespace DatingWeb.Application.Common;

public static class CoupleDisconnectionMessages
{
    public const string ActiveCoupleNotFound = "No active couple was found.";
    public const string CoupleNotFound = "Couple was not found.";
    public const string RequestNotFound = "No couple cancellation request was found.";
    public const string RequestAlreadyPending = "A couple cancellation request is already awaiting a response.";
    public const string RequestResponderOnly = "Only the other active couple member can respond to this request.";
    public const string RequestRequesterOnly = "Only the active member who created this request can escalate it.";
    public const string RequestWithdrawRequesterOnly = "Only the member who created this request can withdraw it.";
    public const string RequestWithdrawNotAllowed = "This request can no longer be withdrawn.";
    public const string RequestNotPending = "This couple cancellation request can no longer be answered.";
    public const string RequestNotEscalatable = "Only a partner-rejected or overdue pending couple cancellation request can be escalated to admin review.";
    public const string RequestNotUnderAdminReview = "This couple cancellation request is not awaiting an admin decision.";
    public const string ReasonTooShort = "The reason is shorter than the configured minimum length.";
    public const string ReasonTooLong = "The reason exceeds the configured maximum length.";
    public const string CoupleNotActive = "Couple is no longer active.";
    public const string CooldownActive = "A new disconnection request cannot be submitted until the cooldown period expires.";
    public const string RequestExpired = "This couple cancellation request has expired.";
}
