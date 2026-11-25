namespace DatingWeb.Application.Common;

public static class ErrorCodes
{
    public const string CommonUnexpectedError = "COMMON_UNEXPECTED_ERROR";
    public const string CommonInvalidRequest = "COMMON_INVALID_REQUEST";
    public const string CommonNotFound = "COMMON_NOT_FOUND";
    public const string CommonForbidden = "COMMON_FORBIDDEN";
    public const string CommonConflict = "COMMON_CONFLICT";
    public const string CommonIdempotencyKeyReusePayloadMismatch = "COMMON_IDEMPOTENCY_KEY_REUSE_PAYLOAD_MISMATCH";
    public const string CommonRateLimited = "COMMON_RATE_LIMITED";

    public const string ValidationRequired = "VALIDATION_REQUIRED";
    public const string ValidationInvalidFormat = "VALIDATION_INVALID_FORMAT";
    public const string ValidationMaxLength = "VALIDATION_MAX_LENGTH";
    public const string ValidationMinLength = "VALIDATION_MIN_LENGTH";
    public const string ValidationOutOfRange = "VALIDATION_OUT_OF_RANGE";

    public const string AuthInvalidCredentials = "AUTH_INVALID_CREDENTIALS";
    public const string AuthUserLocked = "AUTH_USER_LOCKED";
    public const string AuthUserDeleted = "AUTH_USER_DELETED";
    public const string AuthAccessTokenMissing = "AUTH_ACCESS_TOKEN_MISSING";
    public const string AuthAccessTokenInvalid = "AUTH_ACCESS_TOKEN_INVALID";
    public const string AuthAccessTokenExpired = "AUTH_ACCESS_TOKEN_EXPIRED";
    public const string AuthRefreshTokenInvalid = "AUTH_REFRESH_TOKEN_INVALID";
    public const string AuthRefreshTokenExpired = "AUTH_REFRESH_TOKEN_EXPIRED";
    public const string AuthRefreshTokenReused = "AUTH_REFRESH_TOKEN_REUSED";
    public const string AuthRefreshTokenRevoked = "AUTH_REFRESH_TOKEN_REVOKED";
    public const string AuthRoleRequired = "AUTH_ROLE_REQUIRED";
    public const string AuthPermissionRequired = "AUTH_PERMISSION_REQUIRED";
    public const string AuthEmailNotConfirmed = "AUTH_EMAIL_NOT_CONFIRMED";
    public const string AuthEmailOtpInvalid = "AUTH_EMAIL_OTP_INVALID";
    public const string AuthEmailOtpExpired = "AUTH_EMAIL_OTP_EXPIRED";
    public const string AuthEmailOtpTooManyAttempts = "AUTH_EMAIL_OTP_TOO_MANY_ATTEMPTS";
    public const string AuthEmailOtpResendTooSoon = "AUTH_EMAIL_OTP_RESEND_TOO_SOON";
    public const string AuthEmailSmtpNotConfigured = "AUTH_EMAIL_SMTP_NOT_CONFIGURED";
    public const string AuthEmailDeliveryUnavailable = "AUTH_EMAIL_DELIVERY_UNAVAILABLE";

    public const string UserEmailAlreadyExists = "USER_EMAIL_ALREADY_EXISTS";
    public const string UserUsernameAlreadyExists = "USER_USERNAME_ALREADY_EXISTS";
    public const string UserNotFound = "USER_NOT_FOUND";
    public const string UserInvalidStatus = "USER_INVALID_STATUS";

    public const string ProfileNotFound = "PROFILE_NOT_FOUND";
    public const string ProfileAuraIdNotFound = "PROFILE_AURA_ID_NOT_FOUND";
    public const string ProfileAuraIdAlreadyExists = "PROFILE_AURA_ID_ALREADY_EXISTS";
    public const string ProfileAuraIdRegenerateBlocked = "PROFILE_AURA_ID_REGENERATE_BLOCKED";
    public const string ProfileAvatarInvalidFile = "PROFILE_AVATAR_INVALID_FILE";

    public const string CoupleNotFound = "COUPLE_NOT_FOUND";
    public const string CoupleAlreadyActive = "COUPLE_ALREADY_ACTIVE";
    public const string CoupleNotActive = "COUPLE_NOT_ACTIVE";
    public const string CoupleDisconnectedReadonly = "COUPLE_DISCONNECTED_READONLY";
    public const string CoupleMemberNotFound = "COUPLE_MEMBER_NOT_FOUND";
    public const string CoupleCannotInviteSelf = "COUPLE_CANNOT_INVITE_SELF";
    public const string CoupleDisconnectionRequestNotFound = "COUPLE_DISCONNECTION_REQUEST_NOT_FOUND";
    public const string CoupleDisconnectionRequestAlreadyPending = "COUPLE_DISCONNECTION_REQUEST_ALREADY_PENDING";
    public const string CoupleDisconnectionRequestResponderOnly = "COUPLE_DISCONNECTION_REQUEST_RESPONDER_ONLY";
    public const string CoupleDisconnectionRequestRequesterOnly = "COUPLE_DISCONNECTION_REQUEST_REQUESTER_ONLY";
    public const string CoupleDisconnectionRequestNotPending = "COUPLE_DISCONNECTION_REQUEST_NOT_PENDING";
    public const string CoupleDisconnectionRequestNotEscalatable = "COUPLE_DISCONNECTION_REQUEST_NOT_ESCALATABLE";
    public const string CoupleDisconnectionRequestNotUnderAdminReview = "COUPLE_DISCONNECTION_REQUEST_NOT_UNDER_ADMIN_REVIEW";
    public const string CoupleDisconnectionWithdrawNotAllowed = "COUPLE_DISCONNECTION_WITHDRAW_NOT_ALLOWED";
    public const string CoupleDisconnectionCooldownActive = "COUPLE_DISCONNECTION_COOLDOWN_ACTIVE";

    public const string FileNotFound = "FILE_NOT_FOUND";
    public const string FileAccessDenied = "FILE_ACCESS_DENIED";
    public const string FileInvalidFormat = "FILE_INVALID_FORMAT";
    public const string FileSizeExceeded = "FILE_SIZE_EXCEEDED";

    public const string InvitationNotFound = "INVITATION_NOT_FOUND";
    public const string InvitationAlreadyPending = "INVITATION_ALREADY_PENDING";
    public const string InvitationReversePendingExists = "INVITATION_REVERSE_PENDING_EXISTS";
    public const string InvitationExpired = "INVITATION_EXPIRED";
    public const string InvitationNotPending = "INVITATION_NOT_PENDING";
    public const string InvitationReceiverOnly = "INVITATION_RECEIVER_ONLY";
    public const string InvitationSenderOnly = "INVITATION_SENDER_ONLY";
    public const string InvitationAcceptConcurrencyConflict = "INVITATION_ACCEPT_CONCURRENCY_CONFLICT";

    public const string PiggyGoalNotFound = "PIGGY_GOAL_NOT_FOUND";
    public const string PiggyGoalArchived = "PIGGY_GOAL_ARCHIVED";
    public const string PiggyGoalCompletedTransactionBlocked = "PIGGY_GOAL_COMPLETED_TRANSACTION_BLOCKED";
    public const string PiggyTransactionTypeInvalid = "PIGGY_TRANSACTION_TYPE_INVALID";
    public const string PiggyAmountInvalid = "PIGGY_AMOUNT_INVALID";
    public const string PiggyCurrentAmountNegative = "PIGGY_CURRENT_AMOUNT_NEGATIVE";
    public const string PiggyGoalConcurrencyConflict = "PIGGY_GOAL_CONCURRENCY_CONFLICT";
    public const string PiggyTransactionNotFound = "PIGGY_TRANSACTION_NOT_FOUND";
}
