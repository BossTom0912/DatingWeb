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
    public const string CommonServiceUnavailable = "COMMON_SERVICE_UNAVAILABLE";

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
    public const string AuthPasswordResetCodeInvalid = "AUTH_PASSWORD_RESET_CODE_INVALID";
    public const string AuthPasswordResetCodeExpired = "AUTH_PASSWORD_RESET_CODE_EXPIRED";
    public const string AuthPasswordResetTooManyAttempts = "AUTH_PASSWORD_RESET_TOO_MANY_ATTEMPTS";
    public const string AuthPasswordResetResendTooSoon = "AUTH_PASSWORD_RESET_RESEND_TOO_SOON";
    public const string AuthCurrentPasswordInvalid = "AUTH_CURRENT_PASSWORD_INVALID";
    public const string AuthNewPasswordSameAsCurrent = "AUTH_NEW_PASSWORD_SAME_AS_CURRENT";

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
    public const string CoupleHeroSyncRequestNotFound = "COUPLE_HERO_SYNC_REQUEST_NOT_FOUND";
    public const string CoupleHeroSyncTargetOnly = "COUPLE_HERO_SYNC_TARGET_ONLY";
    public const string CoupleHeroSyncNotPending = "COUPLE_HERO_SYNC_NOT_PENDING";
    public const string CoupleConcurrencyConflict = "COUPLE_CONCURRENCY_CONFLICT";

    public const string FileNotFound = "FILE_NOT_FOUND";
    public const string FileAccessDenied = "FILE_ACCESS_DENIED";
    public const string FileInvalidFormat = "FILE_INVALID_FORMAT";
    public const string FileSizeExceeded = "FILE_SIZE_EXCEEDED";
    public const string FileEmpty = "FILE_EMPTY";
    public const string FileTooLarge = "FILE_TOO_LARGE";
    public const string FileExtensionNotAllowed = "FILE_EXTENSION_NOT_ALLOWED";
    public const string FileMimeNotAllowed = "FILE_MIME_NOT_ALLOWED";
    public const string FileOwnerRequired = "FILE_OWNER_REQUIRED";
    public const string FileAttachInvalidProvenance = "FILE_ATTACH_INVALID_PROVENANCE";
    public const string FileStorageFailed = "FILE_STORAGE_FAILED";
    public const string FileConcurrencyConflict = "FILE_CONCURRENCY_CONFLICT";

    public const string MemoryNotFound = "MEMORY_NOT_FOUND";
    public const string MemoryInvalidStatus = "MEMORY_INVALID_STATUS";
    public const string MemoryFileLimitExceeded = "MEMORY_FILE_LIMIT_EXCEEDED";
    public const string MemoryLocationInvalid = "MEMORY_LOCATION_INVALID";
    public const string MemoryCoordinateInvalid = "MEMORY_COORDINATE_INVALID";
    public const string MemoryPublicSharingNotAllowed = "MEMORY_PUBLIC_SHARING_NOT_ALLOWED";
    public const string MemoryCoupleReadonly = "MEMORY_COUPLE_READONLY";
    public const string MemoryConcurrencyConflict = "MEMORY_CONCURRENCY_CONFLICT";

    public const string FoodItemNotFound = "FOOD_ITEM_NOT_FOUND";
    public const string FoodItemDuplicateName = "FOOD_ITEM_DUPLICATE_NAME";
    public const string FoodRouletteEmpty = "FOOD_ROULETTE_EMPTY";
    public const string FoodCoupleReadonly = "FOOD_COUPLE_READONLY";
    public const string FoodCategoryNotFound = "FOOD_CATEGORY_NOT_FOUND";
    public const string FoodCategoryInactive = "FOOD_CATEGORY_INACTIVE";
    public const string FoodItemConcurrencyConflict = "FOOD_ITEM_CONCURRENCY_CONFLICT";

    public const string DatePlanNotFound = "DATE_PLAN_NOT_FOUND";
    public const string DatePlanInvalidStatusTransition = "DATE_PLAN_INVALID_STATUS_TRANSITION";
    public const string DatePlanActivityNotFound = "DATE_PLAN_ACTIVITY_NOT_FOUND";
    public const string DatePlanChecklistItemNotFound = "DATE_PLAN_CHECKLIST_ITEM_NOT_FOUND";
    public const string DatePlanChecklistMutationBlocked = "DATE_PLAN_CHECKLIST_MUTATION_BLOCKED";
    public const string DatePlanPartnerEditDisabled = "DATE_PLAN_PARTNER_EDIT_DISABLED";
    public const string DatePlanDiaryNoteNotFound = "DATE_PLAN_DIARY_NOTE_NOT_FOUND";
    public const string DatePlanDiaryNoteAuthorOnly = "DATE_PLAN_DIARY_NOTE_AUTHOR_ONLY";
    public const string DatePlanDiaryNoteReadonly = "DATE_PLAN_DIARY_NOTE_READONLY";
    public const string DatePlanCoupleReadonly = "DATE_PLAN_COUPLE_READONLY";
    public const string DatePlanBudgetBelowPiggyCurrentAmount = "DATE_PLAN_BUDGET_BELOW_PIGGY_CURRENT_AMOUNT";
    public const string DatePlanConcurrencyConflict = "DATE_PLAN_CONCURRENCY_CONFLICT";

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
    public const string PiggyGoalCurrencyLocked = "PIGGY_GOAL_CURRENCY_LOCKED";
    public const string PiggyAmountExceedsTarget = "PIGGY_AMOUNT_EXCEEDS_TARGET";
    public const string PiggyTransactionTypeInvalid = "PIGGY_TRANSACTION_TYPE_INVALID";
    public const string PiggyAmountInvalid = "PIGGY_AMOUNT_INVALID";
    public const string PiggyCurrentAmountNegative = "PIGGY_CURRENT_AMOUNT_NEGATIVE";
    public const string PiggyGoalConcurrencyConflict = "PIGGY_GOAL_CONCURRENCY_CONFLICT";
    public const string PiggyTransactionNotFound = "PIGGY_TRANSACTION_NOT_FOUND";
    public const string PiggyCoupleReadonly = "PIGGY_COUPLE_READONLY";
    public const string PiggyGoalLinkedToActiveDatePlan = "PIGGY_GOAL_LINKED_TO_ACTIVE_DATE_PLAN";
    public const string PiggyGoalHasTransactions = "PIGGY_GOAL_HAS_TRANSACTIONS";
    public const string PiggyTargetBelowCurrentAmount = "PIGGY_TARGET_BELOW_CURRENT_AMOUNT";

    public const string NotificationNotFound = "NOTIFICATION_NOT_FOUND";
    public const string NotificationNotOwner = "NOTIFICATION_NOT_OWNER";

    public const string ReportNotFound = "REPORT_NOT_FOUND";
    public const string ReportTargetNotFound = "REPORT_TARGET_NOT_FOUND";
    public const string ReportDuplicateOpen = "REPORT_DUPLICATE_OPEN";
    public const string ReportInvalidStatusTransition = "REPORT_INVALID_STATUS_TRANSITION";
    public const string ReportConcurrencyConflict = "REPORT_CONCURRENCY_CONFLICT";
    public const string ReportModerationTargetUnsupported = "REPORT_MODERATION_TARGET_UNSUPPORTED";

    public const string SupportTicketNotFound = "SUPPORT_TICKET_NOT_FOUND";
    public const string SupportTicketClosed = "SUPPORT_TICKET_CLOSED";
    public const string SupportTicketInvalidStatusTransition = "SUPPORT_TICKET_INVALID_STATUS_TRANSITION";
    public const string SupportTicketConcurrencyConflict = "SUPPORT_TICKET_CONCURRENCY_CONFLICT";

    public const string TemplateCodeDuplicate = "TEMPLATE_CODE_DUPLICATE";
    public const string MilestoneTemplateNotFound = "MILESTONE_TEMPLATE_NOT_FOUND";
    public const string MilestoneTemplateInvalidInterval = "MILESTONE_TEMPLATE_INVALID_INTERVAL";

    public const string AdminSelfActionBlocked = "ADMIN_SELF_ACTION_BLOCKED";
    public const string AdminLastAdminProtected = "ADMIN_LAST_ADMIN_PROTECTED";
    public const string AdminSystemRoleProtected = "ADMIN_SYSTEM_ROLE_PROTECTED";
    public const string AdminRoleNotFound = "ADMIN_ROLE_NOT_FOUND";
    public const string AdminRoleCodeDuplicate = "ADMIN_ROLE_CODE_DUPLICATE";
    public const string AdminRoleInUse = "ADMIN_ROLE_IN_USE";
    public const string AdminPermissionInvalid = "ADMIN_PERMISSION_INVALID";
    public const string AdminSettingNotFound = "ADMIN_SETTING_NOT_FOUND";
    public const string AdminSettingInvalidValue = "ADMIN_SETTING_INVALID_VALUE";
}
