using DatingWeb.Application.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace DatingWeb.Infrastructure.Common;

public sealed class DbExceptionMapper : IDbExceptionMapper
{
    public ApplicationResultStatus GetStatusCode(Exception exception)
    {
        if (exception is DbUpdateConcurrencyException)
        {
            return ApplicationResultStatus.Conflict;
        }

        var sqlException = FindSqlException(exception);
        if (sqlException != null)
        {
            return sqlException.Number switch
            {
                1205 => ApplicationResultStatus.Conflict,
                2601 or 2627 => ApplicationResultStatus.Conflict,
                547 => ApplicationResultStatus.ValidationError,
                _ => ApplicationResultStatus.InternalServerError
            };
        }

        return ApplicationResultStatus.InternalServerError;
    }

    public ApplicationError Map(Exception exception)
    {
        return Map(exception, ErrorCodes.PiggyGoalConcurrencyConflict);
    }

    public ApplicationError Map(Exception exception, string? concurrencyErrorCode)
    {
        if (exception is DbUpdateConcurrencyException)
        {
            var resolvedCode = string.IsNullOrWhiteSpace(concurrencyErrorCode)
                ? ErrorCodes.PiggyGoalConcurrencyConflict
                : concurrencyErrorCode;

            return new ApplicationError(
                resolvedCode,
                "The resource has been modified by another concurrent transaction. Please reload and retry.");
        }

        var sqlException = FindSqlException(exception);
        if (sqlException != null)
        {
            return sqlException.Number switch
            {
                1205 => new ApplicationError(
                    ErrorCodes.CommonConflict,
                    "A concurrency conflict occurred due to simultaneous transactions. Please retry your request."),
                2601 or 2627 => MapUniqueConstraint(sqlException.Message),
                547 => new ApplicationError(
                    ErrorCodes.CommonInvalidRequest,
                    "The operation violates a database constraint or reference integrity."),
                _ => new ApplicationError(
                    ErrorCodes.CommonUnexpectedError,
                    "A database error occurred while processing your request.")
            };
        }

        return new ApplicationError(
            ErrorCodes.CommonUnexpectedError,
            "An unexpected error occurred.");
    }

    public ApplicationResult<T> MapFailure<T>(Exception exception, string? concurrencyErrorCode = null)
    {
        var status = GetStatusCode(exception);
        var error = Map(exception, concurrencyErrorCode);
        return ApplicationResult<T>.Failure(status, error.Code, error.Message, error.Field);
    }

    private static ApplicationError MapUniqueConstraint(string message)
    {
        if (message.Contains("UX_IdempotencyRecords_KeyScope", StringComparison.OrdinalIgnoreCase))
        {
            return new ApplicationError(
                ErrorCodes.CommonIdempotencyKeyReusePayloadMismatch,
                "The idempotency key is already being processed or conflicting with an existing record.");
        }
        if (message.Contains("UX_Users_NormalizedEmail", StringComparison.OrdinalIgnoreCase))
        {
            return new ApplicationError(
                ErrorCodes.UserEmailAlreadyExists,
                "An account with this email address already exists.");
        }
        if (message.Contains("UX_Users_NormalizedUserName", StringComparison.OrdinalIgnoreCase))
        {
            return new ApplicationError(
                ErrorCodes.UserUsernameAlreadyExists,
                "An account with this username already exists.");
        }
        if (message.Contains("UX_CoupleDisconnectionRequests_Couple_IsOpen", StringComparison.OrdinalIgnoreCase)
            || message.Contains("UX_CoupleDisconnectionRequests_Couple_Pending", StringComparison.OrdinalIgnoreCase))
        {
            return new ApplicationError(
                ErrorCodes.CoupleDisconnectionRequestAlreadyPending,
                "An unresolved couple disconnection request already exists.");
        }
        if (message.Contains("UX_CoupleMembers_User_Active", StringComparison.OrdinalIgnoreCase))
        {
            return new ApplicationError(
                ErrorCodes.CoupleAlreadyActive,
                "Sender or receiver already has an active couple.");
        }
        if (message.Contains("UX_FoodItems_Couple_Name", StringComparison.OrdinalIgnoreCase))
        {
            return new ApplicationError(
                ErrorCodes.FoodItemDuplicateName,
                "A food item with this name already exists for the couple.");
        }
        if (message.Contains("UX_MemoryImages_FileId", StringComparison.OrdinalIgnoreCase))
        {
            return new ApplicationError(
                ErrorCodes.FileAttachInvalidProvenance,
                "One or more files are already attached to a memory.");
        }
        if (message.Contains("UX_DatePlans_CoverFileId", StringComparison.OrdinalIgnoreCase))
        {
            return new ApplicationError(
                ErrorCodes.FileAttachInvalidProvenance,
                "This file is already attached as a cover on another date plan.");
        }
        if (message.Contains("UX_CoupleHeroSyncRequests_Couple_Pending", StringComparison.OrdinalIgnoreCase))
        {
            return new ApplicationError(
                ErrorCodes.CommonConflict,
                "A hero background sync request is already pending for this couple.");
        }
        if (message.Contains("UX_PiggyBankGoals_DatePlanId", StringComparison.OrdinalIgnoreCase))
        {
            return new ApplicationError(
                ErrorCodes.CommonConflict,
                "A Piggy Bank goal is already linked to this date plan.");
        }

        return new ApplicationError(
            ErrorCodes.CommonConflict,
            "A conflict occurred due to duplicate unique data.");
    }

    private static SqlException? FindSqlException(Exception? exception)
    {
        while (exception != null)
        {
            if (exception is SqlException sqlEx)
            {
                return sqlEx;
            }
            exception = exception.InnerException;
        }
        return null;
    }
}
