using System.Data;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Profile;
using DatingWeb.Contracts.Auth;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DatingWeb.Infrastructure.Auth;

public sealed class AuthService : IAuthService
{
    private const int MaxEmailLength = 256;
    private const int MaxUserNameLength = 100;
    private const int MaxDisplayNameLength = 120;

    // Precomputed dummy PBKDF2 hash used on unknown-user logins to equalize response timing (SEC-M03).
    private static readonly User DummyTimingUser = User.Create(
        "dummy@invalid.local",
        "DUMMY@INVALID.LOCAL",
        "dummy_timing_user",
        "DUMMY_TIMING_USER",
        string.Empty,
        DateTime.UnixEpoch);
    private static readonly string DummyTimingPasswordHash =
        new PasswordHasher<User>().HashPassword(DummyTimingUser, "Dummy!TimingEqualization#2027");

    private const string AuditActionPasswordResetRequested = "AUTH_PASSWORD_RESET_REQUESTED";
    private const string AuditActionPasswordResetCompleted = "AUTH_PASSWORD_RESET_COMPLETED";
    private const string AuditActionPasswordChanged = "AUTH_PASSWORD_CHANGED";
    private const string RefreshTokenReusedReason = "RefreshTokenReused";
    private const string NeutralPasswordResetDispatchMessage =
        "Nếu email hợp lệ và tài khoản đang hoạt động, mã đặt lại mật khẩu đã được gửi. Vui lòng kiểm tra hộp thư của bạn.";

    private readonly DatingWebDbContext _dbContext;
    private readonly IPasswordHashService _passwordHashService;
    private readonly ITokenService _tokenService;
    private readonly IAuraIdGenerator _auraIdGenerator;
    private readonly JwtOptions _jwtOptions;
    private readonly AuthOptions _authOptions;
    private readonly EmailVerificationOptions _emailVerificationOptions;
    private readonly PasswordResetOptions _passwordResetOptions;
    private readonly IEmailSender _emailSender;
    private readonly IPasswordHasher<PendingRegistration> _pendingRegistrationHasher;
    private readonly IPasswordHasher<PasswordResetToken> _passwordResetTokenHasher;
    private readonly TimeProvider _timeProvider;
    private readonly IUserSessionSecurityValidator? _sessionSecurityValidator;
    private readonly IAppSettingReader? _appSettingReader;
    private readonly IAuditWriter? _auditWriter;
    private readonly IRealtimeCoupleNotifier? _realtimeNotifier;
    private readonly ILogger<AuthService>? _logger;

    private sealed record PendingRegistrationSnapshot(
        string UserName,
        string NormalizedUserName,
        string DisplayName,
        string PasswordHash,
        string CodeHash,
        DateTime ExpiresAt,
        DateTime LastCodeSentAt,
        int FailedAttemptCount);

    public AuthService(
        DatingWebDbContext dbContext,
        IPasswordHashService passwordHashService,
        ITokenService tokenService,
        IAuraIdGenerator auraIdGenerator,
        IOptions<JwtOptions> jwtOptions,
        IOptions<AuthOptions> authOptions,
        IOptions<EmailVerificationOptions> emailVerificationOptions,
        IEmailSender emailSender,
        IPasswordHasher<PendingRegistration> pendingRegistrationHasher,
        TimeProvider? timeProvider = null,
        IUserSessionSecurityValidator? sessionSecurityValidator = null,
        IAppSettingReader? appSettingReader = null,
        IOptions<PasswordResetOptions>? passwordResetOptions = null,
        IPasswordHasher<PasswordResetToken>? passwordResetTokenHasher = null,
        IAuditWriter? auditWriter = null,
        IRealtimeCoupleNotifier? realtimeNotifier = null,
        ILogger<AuthService>? logger = null)
    {
        _dbContext = dbContext;
        _passwordHashService = passwordHashService;
        _tokenService = tokenService;
        _auraIdGenerator = auraIdGenerator;
        _jwtOptions = jwtOptions.Value;
        _authOptions = authOptions.Value;
        _emailVerificationOptions = emailVerificationOptions.Value;
        _passwordResetOptions = passwordResetOptions?.Value ?? new PasswordResetOptions();
        _emailSender = emailSender;
        _pendingRegistrationHasher = pendingRegistrationHasher;
        _passwordResetTokenHasher = passwordResetTokenHasher ?? new PasswordHasher<PasswordResetToken>();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _sessionSecurityValidator = sessionSecurityValidator;
        _appSettingReader = appSettingReader;
        _auditWriter = auditWriter;
        _realtimeNotifier = realtimeNotifier;
        _logger = logger;
    }

    public async Task<ApplicationResult<EmailVerificationDispatchResponse>> RegisterAsync(
        RegisterRequest request,
        CancellationToken cancellationToken)
    {
        var validationError = ValidateRegisterRequest(request);
        if (validationError is not null)
        {
            return ApplicationResult<EmailVerificationDispatchResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                validationError.Code,
                validationError.Message,
                validationError.Field);
        }

        var smtpConfigurationError = ValidateSmtpConfiguration<EmailVerificationDispatchResponse>();
        if (smtpConfigurationError is not null)
        {
            return smtpConfigurationError;
        }

        var email = request.Email.Trim();
        var userName = request.UserName.Trim();
        var displayName = request.DisplayName.Trim();
        var normalizedEmail = Normalize(email);
        var normalizedUserName = Normalize(userName);

        Guid pendingId;
        string code;
        string codeHash;
        DateTime expiresAt;
        PendingRegistrationSnapshot? previousSnapshot = null;

        await using (var transaction = _dbContext.Database.IsRelational()
            ? await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            : null)
        {
            try
            {
                await AcquireRegistrationLocksAsync([GetEmailLockKey(normalizedEmail), GetUserNameLockKey(normalizedUserName)], cancellationToken);

                var now = _timeProvider.GetUtcNow().UtcDateTime;

                var existingEmailUser = await _dbContext.Users.SingleOrDefaultAsync(
                    user => user.NormalizedEmail == normalizedEmail && !user.IsDeleted,
                    cancellationToken);
                if (existingEmailUser?.EmailConfirmed == true)
                {
                    await RollbackIfActiveAsync(transaction);
                    return ApplicationResult<EmailVerificationDispatchResponse>.Failure(
                        ApplicationResultStatus.Conflict,
                        ErrorCodes.UserEmailAlreadyExists,
                        "Email is already registered.",
                        nameof(RegisterRequest.Email));
                }

                var existingUserNameUser = await _dbContext.Users.SingleOrDefaultAsync(
                    user => user.NormalizedUserName == normalizedUserName && !user.IsDeleted,
                    cancellationToken);
                if (existingUserNameUser is not null
                    && existingUserNameUser.Id != existingEmailUser?.Id
                    && existingUserNameUser.EmailConfirmed)
                {
                    await RollbackIfActiveAsync(transaction);
                    return ApplicationResult<EmailVerificationDispatchResponse>.Failure(
                        ApplicationResultStatus.Conflict,
                        ErrorCodes.UserUsernameAlreadyExists,
                        "Username is already registered.",
                        nameof(RegisterRequest.UserName));
                }

                var existingPendingRegistration = await _dbContext.PendingRegistrations
                    .SingleOrDefaultAsync(registration => registration.NormalizedEmail == normalizedEmail, cancellationToken);

                if (existingPendingRegistration is not null && existingPendingRegistration.ExpiresAt > now)
                {
                    if (existingPendingRegistration.LastCodeSentAt.AddSeconds(_emailVerificationOptions.ResendCooldownSeconds) > now)
                    {
                        await RollbackIfActiveAsync(transaction);
                        return ApplicationResult<EmailVerificationDispatchResponse>.Failure(
                            ApplicationResultStatus.Conflict,
                            ErrorCodes.AuthEmailOtpResendTooSoon,
                            "A verification code was already sent. Enter it or wait before requesting another code.",
                            nameof(RegisterRequest.Email));
                    }
                }

                var conflictingUserNamePending = await _dbContext.PendingRegistrations
                    .SingleOrDefaultAsync(
                        registration => registration.NormalizedUserName == normalizedUserName
                            && (existingPendingRegistration == null || registration.Id != existingPendingRegistration.Id),
                        cancellationToken);

                if (conflictingUserNamePending is not null && conflictingUserNamePending.ExpiresAt > now)
                {
                    await RollbackIfActiveAsync(transaction);
                    return ApplicationResult<EmailVerificationDispatchResponse>.Failure(
                        ApplicationResultStatus.Conflict,
                        ErrorCodes.UserUsernameAlreadyExists,
                        "Username is being verified by another registration.",
                        nameof(RegisterRequest.UserName));
                }

                var passwordHashSubject = User.Create(email, normalizedEmail, userName, normalizedUserName, string.Empty, now);
                var passwordHash = _passwordHashService.HashPassword(passwordHashSubject, request.Password);
                code = GenerateVerificationCode(_emailVerificationOptions.CodeLength);
                expiresAt = now.AddMinutes(_emailVerificationOptions.CodeExpiryMinutes);

                var hashTarget = existingPendingRegistration ?? PendingRegistration.Create(
                    email,
                    normalizedEmail,
                    userName,
                    normalizedUserName,
                    displayName,
                    passwordHash,
                    string.Empty,
                    expiresAt,
                    now);
                codeHash = _pendingRegistrationHasher.HashPassword(hashTarget, code);

                if (conflictingUserNamePending is not null && conflictingUserNamePending.ExpiresAt <= now)
                {
                    if (_dbContext.Database.IsRelational())
                    {
                        _dbContext.Entry(conflictingUserNamePending).State = EntityState.Detached;
                        await _dbContext.PendingRegistrations
                            .Where(r => r.Id == conflictingUserNamePending.Id && r.ExpiresAt <= now)
                            .ExecuteDeleteAsync(cancellationToken);
                    }
                    else
                    {
                        _dbContext.PendingRegistrations.Remove(conflictingUserNamePending);
                    }
                }

                if (existingPendingRegistration is not null)
                {
                    previousSnapshot = new PendingRegistrationSnapshot(
                        existingPendingRegistration.UserName,
                        existingPendingRegistration.NormalizedUserName,
                        existingPendingRegistration.DisplayName,
                        existingPendingRegistration.PasswordHash,
                        existingPendingRegistration.CodeHash,
                        existingPendingRegistration.ExpiresAt,
                        existingPendingRegistration.LastCodeSentAt,
                        existingPendingRegistration.FailedAttemptCount);

                    existingPendingRegistration.RefreshRegistration(
                        userName,
                        normalizedUserName,
                        displayName,
                        passwordHash,
                        codeHash,
                        expiresAt,
                        now);
                    pendingId = existingPendingRegistration.Id;
                }
                else
                {
                    hashTarget.ReplaceVerificationCode(codeHash, expiresAt, now);
                    _dbContext.PendingRegistrations.Add(hashTarget);
                    pendingId = hashTarget.Id;
                }

                try
                {
                    await _dbContext.SaveChangesAsync(cancellationToken);
                    if (transaction is not null)
                    {
                        await transaction.CommitAsync(cancellationToken);
                    }
                }
                catch (DbUpdateConcurrencyException)
                {
                    await RollbackIfActiveAsync(transaction);
                    return ApplicationResult<EmailVerificationDispatchResponse>.Failure(
                        ApplicationResultStatus.Conflict,
                        ErrorCodes.AuthEmailOtpResendTooSoon,
                        "A registration request for this account is already in progress. Please wait and try again.",
                        nameof(RegisterRequest.Email));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    await RollbackIfActiveAsync(transaction);
                    var mapped = MapRegistrationConflictFailure<EmailVerificationDispatchResponse>(ex);
                    if (mapped is not null)
                    {
                        return mapped;
                    }

                    _logger?.LogError(ex, "Unexpected database error while persisting pending registration.");
                    throw;
                }
            }
            catch (Exception ex) when (IsDeadlock(ex))
            {
                await RollbackIfActiveAsync(transaction);
                return ApplicationResult<EmailVerificationDispatchResponse>.Failure(
                    ApplicationResultStatus.Conflict,
                    ErrorCodes.AuthEmailOtpResendTooSoon,
                    "A registration request for this account is already in progress. Please wait and try again.",
                    nameof(RegisterRequest.Email));
            }
            catch (OperationCanceledException)
            {
                await RollbackIfActiveAsync(transaction);
                throw;
            }
        }

        // Send SMTP outside SQL transaction and sp_getapplock; compensate in a short transaction on failure.
        try
        {
            await _emailSender.SendEmailVerificationCodeAsync(email, displayName, code, expiresAt, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            await CompensatePendingRegistrationAsync(
                normalizedEmail,
                normalizedUserName,
                pendingId,
                codeHash,
                previousSnapshot);
            throw;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(
                "Failed to deliver registration verification email. ErrorType={ErrorType}",
                ex.GetType().Name);
            await CompensatePendingRegistrationAsync(
                normalizedEmail,
                normalizedUserName,
                pendingId,
                codeHash,
                previousSnapshot);
            return ApplicationResult<EmailVerificationDispatchResponse>.Failure(
                ApplicationResultStatus.ServiceUnavailable,
                ErrorCodes.AuthEmailDeliveryUnavailable,
                "Could not deliver the verification email. Check SMTP configuration and try again.");
        }

        return ApplicationResult<EmailVerificationDispatchResponse>.Success(
            new EmailVerificationDispatchResponse(email, expiresAt),
            ApplicationResultStatus.Created);
    }

    public async Task<ApplicationResult<AuthTokenResponse>> VerifyEmailAsync(
        VerifyEmailRequest request,
        string? deviceInfo,
        string? ipAddress,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Email)
            || request.Email.Trim().Length > MaxEmailLength
            || !IsValidEmail(request.Email))
        {
            return ApplicationResult<AuthTokenResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "Email format is invalid.",
                nameof(VerifyEmailRequest.Email));
        }

        if (string.IsNullOrWhiteSpace(request.Code) || request.Code.Trim().Length != _emailVerificationOptions.CodeLength
            || !request.Code.Trim().All(char.IsAsciiDigit))
        {
            return ApplicationResult<AuthTokenResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "Verification code format is invalid.",
                nameof(VerifyEmailRequest.Code));
        }

        var normalizedEmail = Normalize(request.Email);

        await using var transaction = _dbContext.Database.IsRelational()
            ? await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;

        try
        {
            await AcquireRegistrationLocksAsync([GetEmailLockKey(normalizedEmail)], cancellationToken);

            var pendingRegistration = await _dbContext.PendingRegistrations.SingleOrDefaultAsync(
                candidate => candidate.NormalizedEmail == normalizedEmail,
                cancellationToken);

            if (pendingRegistration is null)
            {
                await RollbackIfActiveAsync(transaction);
                return ApplicationResult<AuthTokenResponse>.Failure(
                    ApplicationResultStatus.Unauthorized,
                    ErrorCodes.AuthEmailOtpInvalid,
                    "Verification code is invalid.");
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            if (pendingRegistration.ExpiresAt <= now)
            {
                _dbContext.PendingRegistrations.Remove(pendingRegistration);
                await _dbContext.SaveChangesAsync(cancellationToken);
                if (transaction is not null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }

                return ApplicationResult<AuthTokenResponse>.Failure(
                    ApplicationResultStatus.Unauthorized,
                    ErrorCodes.AuthEmailOtpExpired,
                    "Verification code has expired. Request a new code.");
            }

            if (pendingRegistration.FailedAttemptCount >= _emailVerificationOptions.MaxFailedAttempts)
            {
                _dbContext.PendingRegistrations.Remove(pendingRegistration);
                await _dbContext.SaveChangesAsync(cancellationToken);
                if (transaction is not null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }

                return ApplicationResult<AuthTokenResponse>.Failure(
                    ApplicationResultStatus.Unauthorized,
                    ErrorCodes.AuthEmailOtpTooManyAttempts,
                    "Too many invalid verification attempts. Request a new code.");
            }

            var verificationResult = _pendingRegistrationHasher.VerifyHashedPassword(
                pendingRegistration,
                pendingRegistration.CodeHash,
                request.Code.Trim());

            if (verificationResult == PasswordVerificationResult.Failed)
            {
                pendingRegistration.RecordFailedAttempt();
                await _dbContext.SaveChangesAsync(cancellationToken);
                if (transaction is not null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }

                return ApplicationResult<AuthTokenResponse>.Failure(
                    ApplicationResultStatus.Unauthorized,
                    ErrorCodes.AuthEmailOtpInvalid,
                    "Verification code is invalid.",
                    nameof(VerifyEmailRequest.Code));
            }

            await AcquireRegistrationLocksAsync([GetUserNameLockKey(pendingRegistration.NormalizedUserName)], cancellationToken);

            var existingEmailUser = await _dbContext.Users.SingleOrDefaultAsync(
                candidate => candidate.NormalizedEmail == pendingRegistration.NormalizedEmail && !candidate.IsDeleted,
                cancellationToken);
            if (existingEmailUser?.EmailConfirmed == true)
            {
                await RollbackIfActiveAsync(transaction);
                return ApplicationResult<AuthTokenResponse>.Failure(
                    ApplicationResultStatus.Conflict,
                    ErrorCodes.UserEmailAlreadyExists,
                    "Email is already registered.",
                    nameof(VerifyEmailRequest.Email));
            }

            var existingUserNameUser = await _dbContext.Users.SingleOrDefaultAsync(
                candidate => candidate.NormalizedUserName == pendingRegistration.NormalizedUserName && !candidate.IsDeleted,
                cancellationToken);
            if (existingUserNameUser is not null
                && existingUserNameUser.Id != existingEmailUser?.Id
                && existingUserNameUser.EmailConfirmed)
            {
                await RollbackIfActiveAsync(transaction);
                return ApplicationResult<AuthTokenResponse>.Failure(
                    ApplicationResultStatus.Conflict,
                    ErrorCodes.UserUsernameAlreadyExists,
                    "Username is already registered.");
            }

            var userRole = await _dbContext.Roles
                .AsNoTracking()
                .SingleOrDefaultAsync(role => role.Code == AuthRoles.User, cancellationToken);
            if (userRole is null)
            {
                await RollbackIfActiveAsync(transaction);
                return ApplicationResult<AuthTokenResponse>.Failure(
                    ApplicationResultStatus.Conflict,
                    ErrorCodes.AuthRoleRequired,
                    "USER role seed is missing.");
            }

            var auraId = await _auraIdGenerator.GenerateUniqueAuraIdAsync(cancellationToken);
            if (auraId is null)
            {
                await RollbackIfActiveAsync(transaction);
                return ApplicationResult<AuthTokenResponse>.Failure(
                    ApplicationResultStatus.Conflict,
                    ErrorCodes.ProfileAuraIdAlreadyExists,
                    "Could not generate a unique Aura ID.");
            }

            if (existingEmailUser is not null)
            {
                existingEmailUser.DiscardUnconfirmedRegistration(now);
            }

            if (existingUserNameUser is not null && existingUserNameUser.Id != existingEmailUser?.Id)
            {
                existingUserNameUser.DiscardUnconfirmedRegistration(now);
            }

            var user = User.Create(
                pendingRegistration.Email,
                pendingRegistration.NormalizedEmail,
                pendingRegistration.UserName,
                pendingRegistration.NormalizedUserName,
                pendingRegistration.PasswordHash,
                now);
            user.ConfirmEmail(now);
            user.RecordLogin(now);

            var profile = UserProfile.Create(user.Id, pendingRegistration.DisplayName, auraId, now);
            var roleAssignment = UserRole.Create(user.Id, userRole.Id, assignedByUserId: null, now);
            var notificationSetting = NotificationSetting.Create(user.Id);

            var permissions = await GetPermissionCodesForRoleIdsAsync([userRole.Id], cancellationToken);
            var refreshTokenDays = await GetRefreshTokenDaysAsync(cancellationToken);
            var response = StageNewTokenSession(
                user,
                profile.DisplayName,
                [userRole.Code],
                permissions,
                deviceInfo,
                ipAddress,
                now,
                refreshTokenDays);

            _dbContext.Users.Add(user);
            _dbContext.UserProfiles.Add(profile);
            _dbContext.UserRoles.Add(roleAssignment);
            _dbContext.NotificationSettings.Add(notificationSetting);
            _dbContext.PendingRegistrations.Remove(pendingRegistration);

            try
            {
                await _dbContext.SaveChangesAsync(cancellationToken);
                if (transaction is not null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }
            }
            catch (DbUpdateConcurrencyException)
            {
                await RollbackIfActiveAsync(transaction);
                return ApplicationResult<AuthTokenResponse>.Failure(
                    ApplicationResultStatus.Unauthorized,
                    ErrorCodes.AuthEmailOtpInvalid,
                    "Verification code is invalid.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await RollbackIfActiveAsync(transaction);
                var mapped = MapVerifyConflictFailure(ex);
                if (mapped is not null)
                {
                    return mapped;
                }

                _logger?.LogError(ex, "Unexpected database error while verifying registration OTP.");
                throw;
            }

            return ApplicationResult<AuthTokenResponse>.Success(response);
        }
        catch (Exception ex) when (IsDeadlock(ex))
        {
            await RollbackIfActiveAsync(transaction);
            return ApplicationResult<AuthTokenResponse>.Failure(
                ApplicationResultStatus.Unauthorized,
                ErrorCodes.AuthEmailOtpInvalid,
                "Verification code is invalid.");
        }
        catch (OperationCanceledException)
        {
            await RollbackIfActiveAsync(transaction);
            throw;
        }
    }

    public async Task<ApplicationResult<EmailVerificationDispatchResponse>> ResendEmailVerificationAsync(
        ResendEmailVerificationRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Email)
            || request.Email.Trim().Length > MaxEmailLength
            || !IsValidEmail(request.Email))
        {
            return ApplicationResult<EmailVerificationDispatchResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "Email format is invalid.",
                nameof(ResendEmailVerificationRequest.Email));
        }

        var smtpConfigurationError = ValidateSmtpConfiguration<EmailVerificationDispatchResponse>();
        if (smtpConfigurationError is not null)
        {
            return smtpConfigurationError;
        }

        var normalizedEmail = Normalize(request.Email);

        Guid pendingId;
        string recipientEmail;
        string displayName;
        string code;
        string codeHash;
        DateTime expiresAt;
        PendingRegistrationSnapshot previousSnapshot;

        await using (var transaction = _dbContext.Database.IsRelational()
            ? await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            : null)
        {
            try
            {
                await AcquireRegistrationLocksAsync([GetEmailLockKey(normalizedEmail)], cancellationToken);

                var pendingRegistration = await _dbContext.PendingRegistrations.SingleOrDefaultAsync(
                    candidate => candidate.NormalizedEmail == normalizedEmail,
                    cancellationToken);

                if (pendingRegistration is null)
                {
                    await RollbackIfActiveAsync(transaction);
                    return ApplicationResult<EmailVerificationDispatchResponse>.Failure(
                        ApplicationResultStatus.Unauthorized,
                        ErrorCodes.AuthEmailOtpExpired,
                        "The verification code has expired. Register again to request a new code.");
                }

                var now = _timeProvider.GetUtcNow().UtcDateTime;
                if (pendingRegistration.ExpiresAt <= now)
                {
                    _dbContext.PendingRegistrations.Remove(pendingRegistration);
                    await _dbContext.SaveChangesAsync(cancellationToken);
                    if (transaction is not null)
                    {
                        await transaction.CommitAsync(cancellationToken);
                    }

                    return ApplicationResult<EmailVerificationDispatchResponse>.Failure(
                        ApplicationResultStatus.Unauthorized,
                        ErrorCodes.AuthEmailOtpExpired,
                        "The verification code has expired. Register again to request a new code.");
                }

                if (pendingRegistration.LastCodeSentAt.AddSeconds(_emailVerificationOptions.ResendCooldownSeconds) > now)
                {
                    await RollbackIfActiveAsync(transaction);
                    return ApplicationResult<EmailVerificationDispatchResponse>.Failure(
                        ApplicationResultStatus.Conflict,
                        ErrorCodes.AuthEmailOtpResendTooSoon,
                        "Please wait before requesting another verification code.");
                }

                previousSnapshot = new PendingRegistrationSnapshot(
                    pendingRegistration.UserName,
                    pendingRegistration.NormalizedUserName,
                    pendingRegistration.DisplayName,
                    pendingRegistration.PasswordHash,
                    pendingRegistration.CodeHash,
                    pendingRegistration.ExpiresAt,
                    pendingRegistration.LastCodeSentAt,
                    pendingRegistration.FailedAttemptCount);

                pendingId = pendingRegistration.Id;
                recipientEmail = pendingRegistration.Email;
                displayName = pendingRegistration.DisplayName;
                code = GenerateVerificationCode(_emailVerificationOptions.CodeLength);
                expiresAt = now.AddMinutes(_emailVerificationOptions.CodeExpiryMinutes);
                codeHash = _pendingRegistrationHasher.HashPassword(pendingRegistration, code);

                pendingRegistration.ReplaceVerificationCode(codeHash, expiresAt, now);

                try
                {
                    await _dbContext.SaveChangesAsync(cancellationToken);
                    if (transaction is not null)
                    {
                        await transaction.CommitAsync(cancellationToken);
                    }
                }
                catch (DbUpdateConcurrencyException)
                {
                    await RollbackIfActiveAsync(transaction);
                    return ApplicationResult<EmailVerificationDispatchResponse>.Failure(
                        ApplicationResultStatus.Unauthorized,
                        ErrorCodes.AuthEmailOtpExpired,
                        "The verification code has expired. Register again to request a new code.");
                }
            }
            catch (Exception ex) when (IsDeadlock(ex))
            {
                await RollbackIfActiveAsync(transaction);
                return ApplicationResult<EmailVerificationDispatchResponse>.Failure(
                    ApplicationResultStatus.Conflict,
                    ErrorCodes.AuthEmailOtpResendTooSoon,
                    "Please wait before requesting another verification code.");
            }
            catch (OperationCanceledException)
            {
                await RollbackIfActiveAsync(transaction);
                throw;
            }
            catch (Exception ex)
            {
                await RollbackIfActiveAsync(transaction);
                _logger?.LogError(ex, "Unexpected database error while preparing resend verification email.");
                throw;
            }
        }

        // Dispatch SMTP outside SQL transaction and sp_getapplock; restore previous OTP & cooldown on failure.
        try
        {
            await _emailSender.SendEmailVerificationCodeAsync(
                recipientEmail,
                displayName,
                code,
                expiresAt,
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            await CompensatePendingRegistrationAsync(
                normalizedEmail,
                previousSnapshot.NormalizedUserName,
                pendingId,
                codeHash,
                previousSnapshot);
            throw;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(
                "Failed to deliver resend verification email. ErrorType={ErrorType}",
                ex.GetType().Name);
            await CompensatePendingRegistrationAsync(
                normalizedEmail,
                previousSnapshot.NormalizedUserName,
                pendingId,
                codeHash,
                previousSnapshot);
            return ApplicationResult<EmailVerificationDispatchResponse>.Failure(
                ApplicationResultStatus.ServiceUnavailable,
                ErrorCodes.AuthEmailDeliveryUnavailable,
                "Could not deliver the verification email. Check SMTP configuration and try again.");
        }

        return ApplicationResult<EmailVerificationDispatchResponse>.Success(
            new EmailVerificationDispatchResponse(recipientEmail, UtcDateTimeHelper.NormalizeUtc(expiresAt)));
    }

    public async Task<ApplicationResult<AuthTokenResponse>> LoginAsync(
        LoginRequest request,
        string? deviceInfo,
        string? ipAddress,
        CancellationToken cancellationToken)
    {
        if (request is null
            || string.IsNullOrWhiteSpace(request.Login)
            || request.Login.Trim().Length > MaxEmailLength
            || string.IsNullOrWhiteSpace(request.Password)
            || request.Password.Length > _authOptions.PasswordMaxLength)
        {
            return InvalidCredentials();
        }

        var normalizedLogin = Normalize(request.Login);
        var user = normalizedLogin.Contains('@', StringComparison.Ordinal)
            ? await _dbContext.Users
                .SingleOrDefaultAsync(
                    candidate => !candidate.IsDeleted && candidate.NormalizedEmail == normalizedLogin,
                    cancellationToken)
            : await _dbContext.Users
                .SingleOrDefaultAsync(
                    candidate => !candidate.IsDeleted && candidate.NormalizedUserName == normalizedLogin,
                    cancellationToken);

        if (user is null)
        {
            _ = _passwordHashService.VerifyPassword(DummyTimingUser, DummyTimingPasswordHash, request.Password);
            return InvalidCredentials();
        }

        if (!_passwordHashService.VerifyPassword(user, user.PasswordHash, request.Password))
        {
            return InvalidCredentials();
        }

        var statusError = ValidateUserCanAuthenticate<AuthTokenResponse>(user);
        if (statusError is not null)
        {
            return statusError;
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var response = await CreateTokenResponseAsync(user, deviceInfo, ipAddress, now, cancellationToken);
        user.RecordLogin(now);

        await _dbContext.SaveChangesAsync(cancellationToken);

        return ApplicationResult<AuthTokenResponse>.Success(response);
    }

    public async Task<ApplicationResult<AuthTokenResponse>> RefreshAsync(
        RefreshTokenRequest request,
        string? deviceInfo,
        string? ipAddress,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            return ApplicationResult<AuthTokenResponse>.Failure(
                ApplicationResultStatus.Unauthorized,
                ErrorCodes.AuthRefreshTokenInvalid,
                "Refresh token is invalid.",
                nameof(RefreshTokenRequest.RefreshToken));
        }

        var tokenHash = _tokenService.HashRefreshToken(request.RefreshToken);
        var tokenOwnerUserId = await _dbContext.RefreshTokens
            .AsNoTracking()
            .Where(token => token.TokenHash == tokenHash)
            .Select(token => (Guid?)token.UserId)
            .SingleOrDefaultAsync(cancellationToken);

        if (!tokenOwnerUserId.HasValue)
        {
            return ApplicationResult<AuthTokenResponse>.Failure(
                ApplicationResultStatus.Unauthorized,
                ErrorCodes.AuthRefreshTokenInvalid,
                "Refresh token is invalid.",
                nameof(RefreshTokenRequest.RefreshToken));
        }

        var transaction = _dbContext.Database.IsRelational()
            ? await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;

        bool sessionRevokedOnReuse = false;
        Guid revokedUserId = Guid.Empty;
        AuthTokenResponse? rotatedResponse = null;

        try
        {
            await AcquireRefreshLocksAsync(tokenOwnerUserId.Value, tokenHash, cancellationToken);

            var refreshToken = await _dbContext.RefreshTokens
                .SingleOrDefaultAsync(token => token.TokenHash == tokenHash, cancellationToken);

            if (refreshToken is null)
            {
                await RollbackIfActiveAsync(transaction);
                return ApplicationResult<AuthTokenResponse>.Failure(
                    ApplicationResultStatus.Unauthorized,
                    ErrorCodes.AuthRefreshTokenInvalid,
                    "Refresh token is invalid.",
                    nameof(RefreshTokenRequest.RefreshToken));
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            if (refreshToken.IsRevoked())
            {
                var revokedUser = await _dbContext.Users
                    .SingleOrDefaultAsync(candidate => candidate.Id == refreshToken.UserId && !candidate.IsDeleted, cancellationToken);
                revokedUser?.RotateSecurityStamp(now);

                await RevokeAllActiveTokensAsync(
                    refreshToken.UserId,
                    now,
                    cancellationToken,
                    RefreshTokenReusedReason);
                await _dbContext.SaveChangesAsync(cancellationToken);
                await CommitAndDisposeAsync(transaction, cancellationToken);
                transaction = null;

                sessionRevokedOnReuse = true;
                revokedUserId = refreshToken.UserId;
            }
            else if (refreshToken.IsExpired(now))
            {
                refreshToken.Revoke(now);
                await _dbContext.SaveChangesAsync(cancellationToken);
                await CommitAndDisposeAsync(transaction, cancellationToken);
                transaction = null;

                return ApplicationResult<AuthTokenResponse>.Failure(
                    ApplicationResultStatus.Unauthorized,
                    ErrorCodes.AuthRefreshTokenExpired,
                    "Refresh token has expired.",
                    nameof(RefreshTokenRequest.RefreshToken));
            }
            else
            {
                var user = await _dbContext.Users
                    .SingleOrDefaultAsync(candidate => candidate.Id == refreshToken.UserId && !candidate.IsDeleted, cancellationToken);

                if (user is null)
                {
                    await RollbackIfActiveAsync(transaction);
                    return ApplicationResult<AuthTokenResponse>.Failure(
                        ApplicationResultStatus.Unauthorized,
                        ErrorCodes.AuthRefreshTokenInvalid,
                        "Refresh token is invalid.",
                        nameof(RefreshTokenRequest.RefreshToken));
                }

                var statusError = ValidateUserCanAuthenticate<AuthTokenResponse>(user);
                if (statusError is not null)
                {
                    await RollbackIfActiveAsync(transaction);
                    return statusError;
                }

                refreshToken.Revoke(now);
                rotatedResponse = await CreateTokenResponseAsync(user, deviceInfo, ipAddress, now, cancellationToken);

                await _dbContext.SaveChangesAsync(cancellationToken);
                await CommitAndDisposeAsync(transaction, cancellationToken);
                transaction = null;
            }
        }
        catch (Exception ex) when (IsDeadlock(ex))
        {
            await RollbackIfActiveAsync(transaction);
            return ApplicationResult<AuthTokenResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.AuthRefreshTokenReused,
                "Refresh token was already used and has been revoked.",
                nameof(RefreshTokenRequest.RefreshToken));
        }
        catch (OperationCanceledException)
        {
            await RollbackIfActiveAsync(transaction);
            throw;
        }
        catch (Exception ex)
        {
            await RollbackIfActiveAsync(transaction);
            _logger?.LogError(ex, "Unexpected database error during token refresh.");
            throw;
        }
        finally
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }
        }

        if (sessionRevokedOnReuse)
        {
            _sessionSecurityValidator?.InvalidateUser(revokedUserId);
            if (_realtimeNotifier is not null)
            {
                await _realtimeNotifier.NotifyUsersAsync(
                    [revokedUserId],
                    RealtimeCoupleEvents.SessionRevoked,
                    new { reason = RefreshTokenReusedReason },
                    CancellationToken.None);
            }

            return ApplicationResult<AuthTokenResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.AuthRefreshTokenReused,
                "Refresh token was already used and has been revoked.",
                nameof(RefreshTokenRequest.RefreshToken));
        }

        return ApplicationResult<AuthTokenResponse>.Success(rotatedResponse!);
    }

    public async Task<ApplicationResult<LogoutResponse>> LogoutAsync(
        Guid userId,
        LogoutRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            return ApplicationResult<LogoutResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "Refresh token is required.",
                nameof(LogoutRequest.RefreshToken));
        }

        var tokenHash = _tokenService.HashRefreshToken(request.RefreshToken);
        var refreshToken = await _dbContext.RefreshTokens
            .SingleOrDefaultAsync(token => token.UserId == userId && token.TokenHash == tokenHash, cancellationToken);

        if (refreshToken is not null && !refreshToken.IsRevoked())
        {
            refreshToken.Revoke(_timeProvider.GetUtcNow().UtcDateTime);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        return ApplicationResult<LogoutResponse>.Success(new LogoutResponse(true));
    }

    public async Task<ApplicationResult<LogoutAllResponse>> LogoutAllAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        var transaction = _dbContext.Database.IsRelational()
            ? await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;

        int revokedCount;
        try
        {
            await AcquireUserLockAsync(userId, cancellationToken);

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var user = await _dbContext.Users
                .SingleOrDefaultAsync(candidate => candidate.Id == userId && !candidate.IsDeleted, cancellationToken);
            user?.RotateSecurityStamp(now);

            revokedCount = await RevokeAllActiveTokensAsync(userId, now, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);

            await CommitAndDisposeAsync(transaction, cancellationToken);
            transaction = null;
        }
        catch (OperationCanceledException)
        {
            await RollbackIfActiveAsync(transaction);
            throw;
        }
        catch (Exception ex)
        {
            await RollbackIfActiveAsync(transaction);
            _logger?.LogError(ex, "Unexpected database error during logout-all.");
            throw;
        }
        finally
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }
        }

        _sessionSecurityValidator?.InvalidateUser(userId);

        return ApplicationResult<LogoutAllResponse>.Success(new LogoutAllResponse(revokedCount));
    }

    public async Task<ApplicationResult<PasswordResetDispatchResponse>> ForgotPasswordAsync(
        ForgotPasswordRequest request,
        CancellationToken cancellationToken)
    {
        var emailError = ValidateEmailField(request?.Email, nameof(ForgotPasswordRequest.Email));
        if (emailError is not null)
        {
            return ApplicationResult<PasswordResetDispatchResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                emailError.Code,
                emailError.Message,
                emailError.Field);
        }

        var smtpConfigurationError = ValidateSmtpConfiguration<PasswordResetDispatchResponse>();
        if (smtpConfigurationError is not null)
        {
            return smtpConfigurationError;
        }

        var email = request!.Email.Trim();
        var normalizedEmail = Normalize(email);

        Guid userId;
        string recipientEmail;
        string displayName;
        string code;
        DateTime expiresAt;
        DateTime issuedAt;
        Guid newTokenId;
        Guid[] invalidatedTokenIds;
        Guid? auditEventId = null;

        await using (var transaction = _dbContext.Database.IsRelational()
            ? await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            : null)
        {
            try
            {
                await AcquireRegistrationLocksAsync([GetPasswordResetEmailLockKey(normalizedEmail)], cancellationToken);

                var user = await _dbContext.Users
                    .SingleOrDefaultAsync(
                        candidate => candidate.NormalizedEmail == normalizedEmail && !candidate.IsDeleted,
                        cancellationToken);

                // Anti-Enumeration: unknown, deleted, locked, or unconfirmed emails return identical 200 OK without sending mail or creating tokens.
                if (user is null || user.Status != UserStatus.Active || !user.EmailConfirmed)
                {
                    await RollbackIfActiveAsync(transaction);
                    return ApplicationResult<PasswordResetDispatchResponse>.Success(CreateNeutralPasswordResetDispatchResponse());
                }

                var now = _timeProvider.GetUtcNow().UtcDateTime;
                var unusedTokens = await _dbContext.PasswordResetTokens
                    .Where(token => token.UserId == user.Id && token.UsedAt == null)
                    .OrderByDescending(token => token.CreatedAt)
                    .ThenByDescending(token => token.Id)
                    .ToListAsync(cancellationToken);

                // Silent Cooldown (Anti-Enumeration): if an active token is still within ResendCooldownSeconds,
                // do not send another email or overwrite the active OTP, and return the same neutral 200 OK response.
                var latestActiveToken = unusedTokens.FirstOrDefault(token => token.ExpiresAt > now);
                if (latestActiveToken is not null
                    && latestActiveToken.LastCodeSentAt.AddSeconds(_passwordResetOptions.ResendCooldownSeconds) > now)
                {
                    await RollbackIfActiveAsync(transaction);
                    return ApplicationResult<PasswordResetDispatchResponse>.Success(CreateNeutralPasswordResetDispatchResponse());
                }

                code = GeneratePasswordResetCode(_passwordResetOptions.CodeLength);
                expiresAt = now.AddMinutes(_passwordResetOptions.CodeExpiryMinutes);
                issuedAt = now;
                var newToken = PasswordResetToken.Create(user.Id, normalizedEmail, string.Empty, expiresAt, now);
                var codeHash = _passwordResetTokenHasher.HashPassword(newToken, code);
                newToken.SetCodeHash(codeHash);

                displayName = await _dbContext.UserProfiles
                    .AsNoTracking()
                    .Where(profile => profile.UserId == user.Id)
                    .Select(profile => profile.DisplayName)
                    .SingleOrDefaultAsync(cancellationToken) ?? user.UserName;

                userId = user.Id;
                recipientEmail = user.Email;
                newTokenId = newToken.Id;
                invalidatedTokenIds = unusedTokens.Select(token => token.Id).ToArray();

                foreach (var oldToken in unusedTokens)
                {
                    oldToken.MarkUsed(now);
                }

                _dbContext.PasswordResetTokens.Add(newToken);

                if (_auditWriter is not null)
                {
                    auditEventId = Guid.NewGuid();
                    _auditWriter.Stage(
                        actorUserId: user.Id,
                        action: AuditActionPasswordResetRequested,
                        entityName: nameof(PasswordResetToken),
                        entityId: newToken.Id,
                        oldValueJson: null,
                        newValueJson: JsonSerializer.Serialize(new
                        {
                            UserId = user.Id,
                            ExpiresAt = UtcDateTimeHelper.NormalizeUtc(expiresAt),
                            InvalidatedPreviousTokenCount = unusedTokens.Count
                        }),
                        eventId: auditEventId);
                }

                await _dbContext.SaveChangesAsync(cancellationToken);
                if (transaction is not null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }
            }
            catch (Exception ex) when (IsDeadlock(ex))
            {
                await RollbackIfActiveAsync(transaction);
                return ApplicationResult<PasswordResetDispatchResponse>.Success(CreateNeutralPasswordResetDispatchResponse());
            }
            catch (OperationCanceledException)
            {
                await RollbackIfActiveAsync(transaction);
                throw;
            }
            catch (Exception ex)
            {
                await RollbackIfActiveAsync(transaction);
                _logger?.LogError(ex, "Unexpected database error while preparing password reset email.");
                throw;
            }
        }

        // Dispatch SMTP outside SQL transaction and sp_getapplock; compensate in a short transaction on failure.
        try
        {
            await _emailSender.SendPasswordResetCodeAsync(recipientEmail, displayName, code, expiresAt, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            await CompensateForgotPasswordAsync(
                normalizedEmail,
                userId,
                newTokenId,
                invalidatedTokenIds,
                issuedAt,
                auditEventId);
            throw;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(
                "Failed to deliver password reset email. ErrorType={ErrorType}",
                ex.GetType().Name);
            await CompensateForgotPasswordAsync(
                normalizedEmail,
                userId,
                newTokenId,
                invalidatedTokenIds,
                issuedAt,
                auditEventId);
            return ApplicationResult<PasswordResetDispatchResponse>.Failure(
                ApplicationResultStatus.ServiceUnavailable,
                ErrorCodes.AuthEmailDeliveryUnavailable,
                "Could not deliver the password reset email. Check SMTP configuration and try again.");
        }

        return ApplicationResult<PasswordResetDispatchResponse>.Success(CreateNeutralPasswordResetDispatchResponse());
    }

    public async Task<ApplicationResult<PasswordResetResponse>> ResetPasswordAsync(
        ResetPasswordRequest request,
        CancellationToken cancellationToken)
    {
        var emailError = ValidateEmailField(request?.Email, nameof(ResetPasswordRequest.Email));
        if (emailError is not null)
        {
            return ApplicationResult<PasswordResetResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                emailError.Code,
                emailError.Message,
                emailError.Field);
        }

        if (string.IsNullOrWhiteSpace(request!.Code))
        {
            return ApplicationResult<PasswordResetResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "Password reset code is required.",
                nameof(ResetPasswordRequest.Code));
        }

        var trimmedCode = request.Code.Trim();
        if (trimmedCode.Length != _passwordResetOptions.CodeLength || !trimmedCode.All(char.IsAsciiDigit))
        {
            return ApplicationResult<PasswordResetResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "Password reset code format is invalid.",
                nameof(ResetPasswordRequest.Code));
        }

        var newPasswordError = ValidateNewPasswordField(request.NewPassword, nameof(ResetPasswordRequest.NewPassword));
        if (newPasswordError is not null)
        {
            return ApplicationResult<PasswordResetResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                newPasswordError.Code,
                newPasswordError.Message,
                newPasswordError.Field);
        }

        var normalizedEmail = Normalize(request.Email);
        var targetUserId = await _dbContext.Users
            .AsNoTracking()
            .Where(candidate => candidate.NormalizedEmail == normalizedEmail && !candidate.IsDeleted)
            .Select(candidate => (Guid?)candidate.Id)
            .SingleOrDefaultAsync(cancellationToken);

        if (!targetUserId.HasValue)
        {
            return ApplicationResult<PasswordResetResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.AuthPasswordResetCodeInvalid,
                "Password reset code is invalid.",
                nameof(ResetPasswordRequest.Code));
        }

        var transaction = _dbContext.Database.IsRelational()
            ? await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;

        Guid resetUserId;
        try
        {
            await AcquireRegistrationLocksAsync([GetPasswordResetEmailLockKey(normalizedEmail)], cancellationToken);
            await AcquireUserLockAsync(targetUserId.Value, cancellationToken);

            var user = await _dbContext.Users
                .SingleOrDefaultAsync(
                    candidate => candidate.Id == targetUserId.Value && !candidate.IsDeleted,
                    cancellationToken);

            if (user is null || user.Status != UserStatus.Active || !user.EmailConfirmed)
            {
                await RollbackIfActiveAsync(transaction);
                return ApplicationResult<PasswordResetResponse>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.AuthPasswordResetCodeInvalid,
                    "Password reset code is invalid.",
                    nameof(ResetPasswordRequest.Code));
            }

            var unusedTokens = await _dbContext.PasswordResetTokens
                .Where(token => token.UserId == user.Id && token.UsedAt == null)
                .OrderByDescending(token => token.CreatedAt)
                .ThenByDescending(token => token.Id)
                .ToListAsync(cancellationToken);

            var resetToken = unusedTokens.FirstOrDefault();
            if (resetToken is null)
            {
                await RollbackIfActiveAsync(transaction);
                return ApplicationResult<PasswordResetResponse>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.AuthPasswordResetCodeInvalid,
                    "Password reset code is invalid.",
                    nameof(ResetPasswordRequest.Code));
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            if (resetToken.ExpiresAt <= now)
            {
                await RollbackIfActiveAsync(transaction);
                return ApplicationResult<PasswordResetResponse>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.AuthPasswordResetCodeExpired,
                    "Password reset code has expired. Please request a new code.",
                    nameof(ResetPasswordRequest.Code));
            }

            if (resetToken.FailedAttemptCount >= _passwordResetOptions.MaxFailedAttempts)
            {
                await RollbackIfActiveAsync(transaction);
                return ApplicationResult<PasswordResetResponse>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.AuthPasswordResetTooManyAttempts,
                    "Too many invalid password reset attempts. Please request a new code.",
                    nameof(ResetPasswordRequest.Code));
            }

            var verificationResult = _passwordResetTokenHasher.VerifyHashedPassword(
                resetToken,
                resetToken.CodeHash,
                trimmedCode);

            if (verificationResult == PasswordVerificationResult.Failed)
            {
                resetToken.RecordFailedAttempt();
                await _dbContext.SaveChangesAsync(cancellationToken);
                await CommitAndDisposeAsync(transaction, cancellationToken);
                transaction = null;

                if (resetToken.FailedAttemptCount >= _passwordResetOptions.MaxFailedAttempts)
                {
                    return ApplicationResult<PasswordResetResponse>.Failure(
                        ApplicationResultStatus.ValidationError,
                        ErrorCodes.AuthPasswordResetTooManyAttempts,
                        "Too many invalid password reset attempts. Please request a new code.",
                        nameof(ResetPasswordRequest.Code));
                }

                return ApplicationResult<PasswordResetResponse>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.AuthPasswordResetCodeInvalid,
                    "Password reset code is invalid.",
                    nameof(ResetPasswordRequest.Code));
            }

            foreach (var token in unusedTokens)
            {
                token.MarkUsed(now);
            }

            var newPasswordHash = _passwordHashService.HashPassword(user, request.NewPassword);
            user.SetPasswordHash(newPasswordHash);
            user.RotateSecurityStamp(now);

            var revokedCount = await RevokeAllActiveTokensAsync(
                user.Id,
                now,
                cancellationToken,
                RefreshTokenRevocationReasons.PasswordReset);

            _auditWriter?.Stage(
                actorUserId: user.Id,
                action: AuditActionPasswordResetCompleted,
                entityName: nameof(User),
                entityId: user.Id,
                oldValueJson: null,
                newValueJson: JsonSerializer.Serialize(new
                {
                    PasswordResetTokenId = resetToken.Id,
                    SecurityStampRotated = true,
                    RevokedRefreshTokenCount = revokedCount
                }),
                eventId: Guid.NewGuid());

            try
            {
                await _dbContext.SaveChangesAsync(cancellationToken);
                await CommitAndDisposeAsync(transaction, cancellationToken);
                transaction = null;
            }
            catch (DbUpdateConcurrencyException)
            {
                await RollbackIfActiveAsync(transaction);
                return ApplicationResult<PasswordResetResponse>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.AuthPasswordResetCodeInvalid,
                    "Password reset code is invalid.",
                    nameof(ResetPasswordRequest.Code));
            }

            resetUserId = user.Id;
        }
        catch (Exception ex) when (IsDeadlock(ex))
        {
            await RollbackIfActiveAsync(transaction);
            return ApplicationResult<PasswordResetResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.AuthPasswordResetCodeInvalid,
                "Password reset code is invalid.",
                nameof(ResetPasswordRequest.Code));
        }
        catch (OperationCanceledException)
        {
            await RollbackIfActiveAsync(transaction);
            throw;
        }
        catch (Exception ex)
        {
            await RollbackIfActiveAsync(transaction);
            _logger?.LogError(ex, "Unexpected database error during password reset.");
            throw;
        }
        finally
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }
        }

        _sessionSecurityValidator?.InvalidateUser(resetUserId);
        if (_realtimeNotifier is not null)
        {
            await _realtimeNotifier.NotifyUsersAsync(
                [resetUserId],
                RealtimeCoupleEvents.SessionRevoked,
                new { reason = RefreshTokenRevocationReasons.PasswordReset },
                CancellationToken.None);
        }

        return ApplicationResult<PasswordResetResponse>.Success(
            new PasswordResetResponse("Đặt lại mật khẩu thành công. Vui lòng đăng nhập lại bằng mật khẩu mới."));
    }

    public async Task<ApplicationResult<ChangePasswordResponse>> ChangePasswordAsync(
        Guid userId,
        ChangePasswordRequest request,
        CancellationToken cancellationToken)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.CurrentPassword))
        {
            return ApplicationResult<ChangePasswordResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "Current password is required.",
                nameof(ChangePasswordRequest.CurrentPassword));
        }

        if (request.CurrentPassword.Length > _authOptions.PasswordMaxLength)
        {
            return ApplicationResult<ChangePasswordResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.AuthCurrentPasswordInvalid,
                "Current password is incorrect.",
                nameof(ChangePasswordRequest.CurrentPassword));
        }

        var transaction = _dbContext.Database.IsRelational()
            ? await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;

        int revokedCount;
        try
        {
            await AcquireUserLockAsync(userId, cancellationToken);

            var user = await _dbContext.Users
                .SingleOrDefaultAsync(candidate => candidate.Id == userId, cancellationToken);

            if (user is null || user.IsDeleted)
            {
                await RollbackIfActiveAsync(transaction);
                return ApplicationResult<ChangePasswordResponse>.Failure(
                    ApplicationResultStatus.Unauthorized,
                    user is null ? ErrorCodes.AuthAccessTokenInvalid : ErrorCodes.AuthUserDeleted,
                    user is null ? "Access token is invalid." : "User is deleted.");
            }

            var statusError = ValidateUserCanAuthenticate<ChangePasswordResponse>(user);
            if (statusError is not null)
            {
                await RollbackIfActiveAsync(transaction);
                return statusError;
            }

            if (!_passwordHashService.VerifyPassword(user, user.PasswordHash, request.CurrentPassword))
            {
                await RollbackIfActiveAsync(transaction);
                return ApplicationResult<ChangePasswordResponse>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.AuthCurrentPasswordInvalid,
                    "Current password is incorrect.",
                    nameof(ChangePasswordRequest.CurrentPassword));
            }

            var newPasswordError = ValidateNewPasswordField(request.NewPassword, nameof(ChangePasswordRequest.NewPassword));
            if (newPasswordError is not null)
            {
                await RollbackIfActiveAsync(transaction);
                return ApplicationResult<ChangePasswordResponse>.Failure(
                    ApplicationResultStatus.ValidationError,
                    newPasswordError.Code,
                    newPasswordError.Message,
                    newPasswordError.Field);
            }

            if (string.Equals(request.NewPassword, request.CurrentPassword, StringComparison.Ordinal)
                || _passwordHashService.VerifyPassword(user, user.PasswordHash, request.NewPassword))
            {
                await RollbackIfActiveAsync(transaction);
                return ApplicationResult<ChangePasswordResponse>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.AuthNewPasswordSameAsCurrent,
                    "New password must be different from the current password.",
                    nameof(ChangePasswordRequest.NewPassword));
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var newPasswordHash = _passwordHashService.HashPassword(user, request.NewPassword);
            user.SetPasswordHash(newPasswordHash);
            user.RotateSecurityStamp(now);

            var unusedResetTokens = await _dbContext.PasswordResetTokens
                .Where(token => token.UserId == user.Id && token.UsedAt == null)
                .ToListAsync(cancellationToken);
            foreach (var token in unusedResetTokens)
            {
                token.MarkUsed(now);
            }

            revokedCount = await RevokeAllActiveTokensAsync(
                user.Id,
                now,
                cancellationToken,
                RefreshTokenRevocationReasons.PasswordChanged);

            _auditWriter?.Stage(
                actorUserId: user.Id,
                action: AuditActionPasswordChanged,
                entityName: nameof(User),
                entityId: user.Id,
                oldValueJson: null,
                newValueJson: JsonSerializer.Serialize(new
                {
                    SecurityStampRotated = true,
                    RevokedRefreshTokenCount = revokedCount
                }),
                eventId: Guid.NewGuid());

            await _dbContext.SaveChangesAsync(cancellationToken);
            await CommitAndDisposeAsync(transaction, cancellationToken);
            transaction = null;
        }
        catch (Exception ex) when (IsDeadlock(ex))
        {
            await RollbackIfActiveAsync(transaction);
            return ApplicationResult<ChangePasswordResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.CommonConflict,
                "A concurrent security update occurred. Please try again.");
        }
        catch (OperationCanceledException)
        {
            await RollbackIfActiveAsync(transaction);
            throw;
        }
        catch (Exception ex)
        {
            await RollbackIfActiveAsync(transaction);
            _logger?.LogError(ex, "Unexpected database error during password change.");
            throw;
        }
        finally
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }
        }

        _sessionSecurityValidator?.InvalidateUser(userId);
        if (_realtimeNotifier is not null)
        {
            await _realtimeNotifier.NotifyUsersAsync(
                [userId],
                RealtimeCoupleEvents.SessionRevoked,
                new { reason = RefreshTokenRevocationReasons.PasswordChanged },
                CancellationToken.None);
        }

        return ApplicationResult<ChangePasswordResponse>.Success(
            new ChangePasswordResponse(
                "Đổi mật khẩu thành công. Tất cả phiên đăng nhập trước đó đã được thu hồi.",
                revokedCount));
    }

    private async Task<AuthTokenResponse> CreateTokenResponseAsync(
        User user,
        string? deviceInfo,
        string? ipAddress,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var profile = await _dbContext.UserProfiles
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.UserId == user.Id, cancellationToken);

        var roles = await GetRoleCodesAsync(user.Id, cancellationToken);
        var permissions = await GetPermissionCodesAsync(user.Id, cancellationToken);
        var refreshTokenDays = await GetRefreshTokenDaysAsync(cancellationToken);
        return StageNewTokenSession(user, profile?.DisplayName, roles, permissions, deviceInfo, ipAddress, now, refreshTokenDays);
    }

    private Task<int> GetRefreshTokenDaysAsync(CancellationToken cancellationToken)
    {
        return _appSettingReader is not null
            ? _appSettingReader.GetIntAsync(
                AppSettingKeys.AuthRefreshTokenDays,
                _jwtOptions.RefreshTokenDays,
                min: 1,
                max: 365,
                cancellationToken: cancellationToken)
            : Task.FromResult(_jwtOptions.RefreshTokenDays);
    }

    private AuthTokenResponse StageNewTokenSession(
        User user,
        string? displayName,
        IReadOnlyCollection<string> roles,
        IReadOnlyCollection<string> permissions,
        string? deviceInfo,
        string? ipAddress,
        DateTime now,
        int refreshTokenDays)
    {
        var accessToken = _tokenService.GenerateAccessToken(user, displayName, roles, permissions);
        var rawRefreshToken = _tokenService.GenerateRefreshToken();
        var refreshTokenHash = _tokenService.HashRefreshToken(rawRefreshToken);
        var refreshToken = RefreshToken.Create(
            user.Id,
            refreshTokenHash,
            now.AddDays(refreshTokenDays),
            TrimToMaxLength(deviceInfo, 300),
            TrimToMaxLength(ipAddress, 64),
            now);

        _dbContext.RefreshTokens.Add(refreshToken);

        return new AuthTokenResponse(
            accessToken.AccessToken,
            rawRefreshToken,
            accessToken.ExpiresAt,
            new AuthUserResponse(user.Id, user.Email, user.UserName, displayName, roles));
    }

    private async Task<IReadOnlyCollection<string>> GetRoleCodesAsync(Guid userId, CancellationToken cancellationToken)
    {
        return await (
            from userRole in _dbContext.UserRoles.AsNoTracking()
            join role in _dbContext.Roles.AsNoTracking() on userRole.RoleId equals role.Id
            where userRole.UserId == userId
            orderby role.Code
            select role.Code)
            .ToArrayAsync(cancellationToken);
    }

    private async Task<IReadOnlyCollection<string>> GetPermissionCodesAsync(Guid userId, CancellationToken cancellationToken)
    {
        return await (
            from userRole in _dbContext.UserRoles.AsNoTracking()
            join rolePermission in _dbContext.RolePermissions.AsNoTracking() on userRole.RoleId equals rolePermission.RoleId
            join permission in _dbContext.Permissions.AsNoTracking() on rolePermission.PermissionId equals permission.Id
            where userRole.UserId == userId
            orderby permission.Code
            select permission.Code)
            .Distinct()
            .ToArrayAsync(cancellationToken);
    }

    private async Task<IReadOnlyCollection<string>> GetPermissionCodesForRoleIdsAsync(
        IReadOnlyCollection<Guid> roleIds,
        CancellationToken cancellationToken)
    {
        return await (
            from rolePermission in _dbContext.RolePermissions.AsNoTracking()
            join permission in _dbContext.Permissions.AsNoTracking() on rolePermission.PermissionId equals permission.Id
            where roleIds.Contains(rolePermission.RoleId)
            orderby permission.Code
            select permission.Code)
            .Distinct()
            .ToArrayAsync(cancellationToken);
    }

    private async Task<int> RevokeAllActiveTokensAsync(
        Guid userId,
        DateTime revokedAt,
        CancellationToken cancellationToken,
        string? revokedReason = null)
    {
        var activeTokens = await _dbContext.RefreshTokens
            .Where(token => token.UserId == userId && token.RevokedAt == null)
            .ToListAsync(cancellationToken);

        foreach (var token in activeTokens)
        {
            token.Revoke(revokedAt, revokedReason);
        }

        return activeTokens.Count;
    }

    private async Task AcquireRegistrationLocksAsync(
        IEnumerable<string> lockKeys,
        CancellationToken cancellationToken)
    {
        if (!_dbContext.Database.IsSqlServer())
        {
            return;
        }

        var orderedKeys = lockKeys
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToArray();

        const string sql = @"
            DECLARE @rc INT;
            EXEC @rc = sp_getapplock @Resource = {0}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000;
            IF @rc < 0 THROW 50001, 'Could not acquire registration lock.', 1;";

        foreach (var key in orderedKeys)
        {
            await _dbContext.Database.ExecuteSqlRawAsync(sql, [key], cancellationToken);
        }
    }

    private async Task AcquireUserLockAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (!_dbContext.Database.IsSqlServer())
        {
            return;
        }

        const string lockSql = "SELECT Id FROM app.Users WITH (UPDLOCK, ROWLOCK) WHERE Id = @p0";
        await _dbContext.Database.SqlQueryRaw<Guid>(lockSql, userId).ToListAsync(cancellationToken);
    }

    private async Task AcquireRefreshLocksAsync(Guid userId, string tokenHash, CancellationToken cancellationToken)
    {
        if (!_dbContext.Database.IsSqlServer())
        {
            return;
        }

        await AcquireUserLockAsync(userId, cancellationToken);

        const string lockTokenSql = "SELECT Id FROM app.RefreshTokens WITH (UPDLOCK, ROWLOCK) WHERE TokenHash = @p0";
        await _dbContext.Database.SqlQueryRaw<Guid>(lockTokenSql, tokenHash).ToListAsync(cancellationToken);
    }

    private async Task CompensatePendingRegistrationAsync(
        string normalizedEmail,
        string normalizedUserName,
        Guid pendingId,
        string expectedCodeHash,
        PendingRegistrationSnapshot? previousSnapshot)
    {
        try
        {
            _dbContext.ChangeTracker.Clear();

            var transaction = _dbContext.Database.IsRelational()
                ? await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, CancellationToken.None)
                : null;

            try
            {
                var lockKeys = new List<string>(3)
                {
                    GetEmailLockKey(normalizedEmail),
                    GetUserNameLockKey(normalizedUserName)
                };
                if (previousSnapshot is not null)
                {
                    lockKeys.Add(GetUserNameLockKey(previousSnapshot.NormalizedUserName));
                }

                await AcquireRegistrationLocksAsync(lockKeys, CancellationToken.None);

                var pending = await _dbContext.PendingRegistrations
                    .SingleOrDefaultAsync(candidate => candidate.Id == pendingId, CancellationToken.None);

                if (pending is null || !string.Equals(pending.CodeHash, expectedCodeHash, StringComparison.Ordinal))
                {
                    await RollbackIfActiveAsync(transaction);
                    return;
                }

                if (previousSnapshot is null)
                {
                    _dbContext.PendingRegistrations.Remove(pending);
                }
                else
                {
                    var prevUserNameClaimedByConfirmedUser = await _dbContext.Users
                        .AnyAsync(
                            user => !user.IsDeleted
                                && user.EmailConfirmed
                                && user.NormalizedUserName == previousSnapshot.NormalizedUserName,
                            CancellationToken.None);

                    var prevUserNameClaimedByOtherPending = await _dbContext.PendingRegistrations
                        .AnyAsync(
                            candidate => candidate.Id != pending.Id
                                && candidate.NormalizedUserName == previousSnapshot.NormalizedUserName,
                            CancellationToken.None);

                    if (prevUserNameClaimedByConfirmedUser || prevUserNameClaimedByOtherPending)
                    {
                        _dbContext.PendingRegistrations.Remove(pending);
                    }
                    else
                    {
                        pending.RefreshRegistration(
                            previousSnapshot.UserName,
                            previousSnapshot.NormalizedUserName,
                            previousSnapshot.DisplayName,
                            previousSnapshot.PasswordHash,
                            previousSnapshot.CodeHash,
                            previousSnapshot.ExpiresAt,
                            previousSnapshot.LastCodeSentAt);
                        _dbContext.Entry(pending).Property(p => p.FailedAttemptCount).CurrentValue = previousSnapshot.FailedAttemptCount;
                    }
                }

                await _dbContext.SaveChangesAsync(CancellationToken.None);
                await CommitAndDisposeAsync(transaction, CancellationToken.None);
                transaction = null;
            }
            catch
            {
                await RollbackIfActiveAsync(transaction);
                throw;
            }
            finally
            {
                if (transaction is not null)
                {
                    await transaction.DisposeAsync();
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Compensating cleanup for pending registration failed after SMTP dispatch failure.");
        }
    }

    private async Task CompensateForgotPasswordAsync(
        string normalizedEmail,
        Guid userId,
        Guid newTokenId,
        Guid[] invalidatedTokenIds,
        DateTime issuedAt,
        Guid? auditEventId)
    {
        try
        {
            _dbContext.ChangeTracker.Clear();

            var transaction = _dbContext.Database.IsRelational()
                ? await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, CancellationToken.None)
                : null;

            try
            {
                await AcquireRegistrationLocksAsync([GetPasswordResetEmailLockKey(normalizedEmail)], CancellationToken.None);

                var newToken = await _dbContext.PasswordResetTokens
                    .SingleOrDefaultAsync(token => token.Id == newTokenId, CancellationToken.None);

                if (newToken is null || newToken.UsedAt is not null)
                {
                    await RollbackIfActiveAsync(transaction);
                    return;
                }

                _dbContext.PasswordResetTokens.Remove(newToken);

                var hasNewerToken = await _dbContext.PasswordResetTokens
                    .AnyAsync(
                        token => token.UserId == userId
                            && token.Id != newTokenId
                            && !invalidatedTokenIds.Contains(token.Id)
                            && token.CreatedAt >= issuedAt,
                        CancellationToken.None);

                if (!hasNewerToken && invalidatedTokenIds.Length > 0)
                {
                    var tokensToRestore = await _dbContext.PasswordResetTokens
                        .Where(token => invalidatedTokenIds.Contains(token.Id) && token.UsedAt == issuedAt)
                        .ToListAsync(CancellationToken.None);

                    foreach (var oldToken in tokensToRestore)
                    {
                        _dbContext.Entry(oldToken).Property(token => token.UsedAt).CurrentValue = null;
                    }
                }

                if (auditEventId.HasValue)
                {
                    var auditLog = await _dbContext.AuditLogs
                        .SingleOrDefaultAsync(log => log.EventId == auditEventId.Value, CancellationToken.None);
                    if (auditLog is not null)
                    {
                        _dbContext.AuditLogs.Remove(auditLog);
                    }
                }

                await _dbContext.SaveChangesAsync(CancellationToken.None);
                await CommitAndDisposeAsync(transaction, CancellationToken.None);
                transaction = null;
            }
            catch
            {
                await RollbackIfActiveAsync(transaction);
                throw;
            }
            finally
            {
                if (transaction is not null)
                {
                    await transaction.DisposeAsync();
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Compensating cleanup for password reset token failed after SMTP dispatch failure.");
        }
    }

    private static async Task CommitAndDisposeAsync(IDbContextTransaction? transaction, CancellationToken cancellationToken)
    {
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            await transaction.DisposeAsync();
        }
    }

    private static async Task RollbackIfActiveAsync(IDbContextTransaction? transaction)
    {
        if (transaction is not null)
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
    }

    private static ApplicationResult<T>? MapRegistrationConflictFailure<T>(Exception ex)
    {
        if (ex is DbUpdateConcurrencyException)
        {
            return ApplicationResult<T>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.AuthEmailOtpResendTooSoon,
                "A registration request for this account is already in progress. Please wait and try again.",
                nameof(RegisterRequest.Email));
        }

        var sqlEx = FindSqlException(ex);
        if (sqlEx is null)
        {
            return null;
        }

        if (sqlEx.Number == 1205)
        {
            return ApplicationResult<T>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.AuthEmailOtpResendTooSoon,
                "A verification code was already sent. Enter it or wait before requesting another code.",
                nameof(RegisterRequest.Email));
        }

        if (sqlEx.Number is 2601 or 2627)
        {
            if (sqlEx.Message.Contains("UX_PendingRegistrations_NormalizedEmail", StringComparison.OrdinalIgnoreCase))
            {
                return ApplicationResult<T>.Failure(
                    ApplicationResultStatus.Conflict,
                    ErrorCodes.AuthEmailOtpResendTooSoon,
                    "A verification code was already sent. Enter it or wait before requesting another code.",
                    nameof(RegisterRequest.Email));
            }

            if (sqlEx.Message.Contains("UX_PendingRegistrations_NormalizedUserName", StringComparison.OrdinalIgnoreCase))
            {
                return ApplicationResult<T>.Failure(
                    ApplicationResultStatus.Conflict,
                    ErrorCodes.UserUsernameAlreadyExists,
                    "Username is being verified by another registration.",
                    nameof(RegisterRequest.UserName));
            }

            if (sqlEx.Message.Contains("UX_Users_NormalizedEmail", StringComparison.OrdinalIgnoreCase))
            {
                return ApplicationResult<T>.Failure(
                    ApplicationResultStatus.Conflict,
                    ErrorCodes.UserEmailAlreadyExists,
                    "Email is already registered.",
                    nameof(RegisterRequest.Email));
            }

            if (sqlEx.Message.Contains("UX_Users_NormalizedUserName", StringComparison.OrdinalIgnoreCase))
            {
                return ApplicationResult<T>.Failure(
                    ApplicationResultStatus.Conflict,
                    ErrorCodes.UserUsernameAlreadyExists,
                    "Username is already registered.",
                    nameof(RegisterRequest.UserName));
            }
        }

        return null;
    }

    private static ApplicationResult<AuthTokenResponse>? MapVerifyConflictFailure(Exception ex)
    {
        var sqlEx = FindSqlException(ex);
        if (sqlEx is null)
        {
            return null;
        }

        if (sqlEx.Number == 1205)
        {
            return ApplicationResult<AuthTokenResponse>.Failure(
                ApplicationResultStatus.Unauthorized,
                ErrorCodes.AuthEmailOtpInvalid,
                "Verification code is invalid.");
        }

        if (sqlEx.Number is 2601 or 2627)
        {
            if (sqlEx.Message.Contains("UX_Users_NormalizedEmail", StringComparison.OrdinalIgnoreCase))
            {
                return ApplicationResult<AuthTokenResponse>.Failure(
                    ApplicationResultStatus.Conflict,
                    ErrorCodes.UserEmailAlreadyExists,
                    "Email is already registered.");
            }

            if (sqlEx.Message.Contains("UX_Users_NormalizedUserName", StringComparison.OrdinalIgnoreCase))
            {
                return ApplicationResult<AuthTokenResponse>.Failure(
                    ApplicationResultStatus.Conflict,
                    ErrorCodes.UserUsernameAlreadyExists,
                    "Username is already registered.");
            }

            if (sqlEx.Message.Contains("UX_UserProfiles_AuraId", StringComparison.OrdinalIgnoreCase))
            {
                return ApplicationResult<AuthTokenResponse>.Failure(
                    ApplicationResultStatus.Conflict,
                    ErrorCodes.ProfileAuraIdAlreadyExists,
                    "Could not generate a unique Aura ID.");
            }
        }

        return null;
    }

    private static bool IsDeadlock(Exception ex)
    {
        var sqlEx = FindSqlException(ex);
        return sqlEx is not null && sqlEx.Number == 1205;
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

    internal static string GetEmailLockKey(string normalizedEmail) => $"auth:reg:email:{ComputeLockKeyHash(normalizedEmail)}";
    internal static string GetUserNameLockKey(string normalizedUserName) => $"auth:reg:user:{ComputeLockKeyHash(normalizedUserName)}";
    internal static string GetPasswordResetEmailLockKey(string normalizedEmail) => $"auth:pwdreset:email:{ComputeLockKeyHash(normalizedEmail)}";

    private static string ComputeLockKeyHash(string normalizedValue)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalizedValue));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string GenerateVerificationCode(int length)
    {
        if (length is < 4 or > 8)
        {
            throw new InvalidOperationException("EmailVerification:CodeLength must be between 4 and 8.");
        }

        var upperExclusive = (int)Math.Pow(10, length);
        var lowerInclusive = (int)Math.Pow(10, length - 1);
        return RandomNumberGenerator.GetInt32(lowerInclusive, upperExclusive).ToString();
    }

    private static string GeneratePasswordResetCode(int length)
    {
        if (length is < 4 or > 8)
        {
            throw new InvalidOperationException("PasswordReset:CodeLength must be between 4 and 8.");
        }

        var upperExclusive = (int)Math.Pow(10, length);
        return RandomNumberGenerator.GetInt32(0, upperExclusive).ToString($"D{length}");
    }

    private PasswordResetDispatchResponse CreateNeutralPasswordResetDispatchResponse()
    {
        return new PasswordResetDispatchResponse(
            NeutralPasswordResetDispatchMessage,
            _passwordResetOptions.CodeExpiryMinutes,
            _passwordResetOptions.ResendCooldownSeconds);
    }

    private static ApplicationError? ValidateEmailField(string? email, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return new ApplicationError(ErrorCodes.ValidationRequired, "Email is required.", fieldName);
        }

        var trimmedEmail = email.Trim();
        if (trimmedEmail.Length > MaxEmailLength)
        {
            return new ApplicationError(
                ErrorCodes.ValidationMaxLength,
                $"Email cannot exceed {MaxEmailLength} characters.",
                fieldName);
        }

        if (!IsValidEmail(email))
        {
            return new ApplicationError(ErrorCodes.ValidationInvalidFormat, "Email format is invalid.", fieldName);
        }

        return null;
    }

    private ApplicationError? ValidateNewPasswordField(string? newPassword, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(newPassword))
        {
            return new ApplicationError(ErrorCodes.ValidationRequired, "New password is required and cannot contain only whitespace.", fieldName);
        }

        if (newPassword.Length < _authOptions.PasswordMinLength)
        {
            return new ApplicationError(
                ErrorCodes.ValidationMinLength,
                $"New password must be at least {_authOptions.PasswordMinLength} characters.",
                fieldName);
        }

        if (newPassword.Length > _authOptions.PasswordMaxLength)
        {
            return new ApplicationError(
                ErrorCodes.ValidationMaxLength,
                $"New password cannot exceed {_authOptions.PasswordMaxLength} characters.",
                fieldName);
        }

        return null;
    }

    private ApplicationResult<T>? ValidateSmtpConfiguration<T>()
    {
        if (!string.IsNullOrWhiteSpace(_emailVerificationOptions.SmtpHost)
            && !string.IsNullOrWhiteSpace(_emailVerificationOptions.SmtpUserName)
            && !string.IsNullOrWhiteSpace(_emailVerificationOptions.SmtpPassword)
            && !string.IsNullOrWhiteSpace(_emailVerificationOptions.SenderEmail))
        {
            return null;
        }

        return ApplicationResult<T>.Failure(
            ApplicationResultStatus.ServiceUnavailable,
            ErrorCodes.AuthEmailSmtpNotConfigured,
            "Email delivery is not configured. Complete SMTP settings and try again.");
    }

    private ApplicationError? ValidateRegisterRequest(RegisterRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Email))
        {
            return new ApplicationError(ErrorCodes.ValidationRequired, "Email is required.", nameof(RegisterRequest.Email));
        }

        var trimmedEmail = request.Email.Trim();
        if (trimmedEmail.Length > MaxEmailLength)
        {
            return new ApplicationError(
                ErrorCodes.ValidationMaxLength,
                $"Email cannot exceed {MaxEmailLength} characters.",
                nameof(RegisterRequest.Email));
        }

        if (!IsValidEmail(request.Email))
        {
            return new ApplicationError(ErrorCodes.ValidationInvalidFormat, "Email format is invalid.", nameof(RegisterRequest.Email));
        }

        if (string.IsNullOrWhiteSpace(request.UserName))
        {
            return new ApplicationError(ErrorCodes.ValidationRequired, "Username is required.", nameof(RegisterRequest.UserName));
        }

        var trimmedUserName = request.UserName.Trim();
        if (trimmedUserName.Length > MaxUserNameLength)
        {
            return new ApplicationError(
                ErrorCodes.ValidationMaxLength,
                $"Username cannot exceed {MaxUserNameLength} characters.",
                nameof(RegisterRequest.UserName));
        }

        if (!IsValidUserName(trimmedUserName))
        {
            return new ApplicationError(
                ErrorCodes.ValidationInvalidFormat,
                "Username may only contain letters, digits, dots, underscores, or hyphens and cannot contain '@'.",
                nameof(RegisterRequest.UserName));
        }

        if (string.IsNullOrWhiteSpace(request.DisplayName))
        {
            return new ApplicationError(ErrorCodes.ValidationRequired, "Display name is required.", nameof(RegisterRequest.DisplayName));
        }

        if (request.DisplayName.Trim().Length > MaxDisplayNameLength)
        {
            return new ApplicationError(
                ErrorCodes.ValidationMaxLength,
                $"Display name cannot exceed {MaxDisplayNameLength} characters.",
                nameof(RegisterRequest.DisplayName));
        }

        if (string.IsNullOrWhiteSpace(request.Password))
        {
            return new ApplicationError(ErrorCodes.ValidationRequired, "Password is required.", nameof(RegisterRequest.Password));
        }

        if (request.Password.Length < _authOptions.PasswordMinLength)
        {
            return new ApplicationError(
                ErrorCodes.ValidationMinLength,
                $"Password must be at least {_authOptions.PasswordMinLength} characters.",
                nameof(RegisterRequest.Password));
        }

        if (request.Password.Length > _authOptions.PasswordMaxLength)
        {
            return new ApplicationError(
                ErrorCodes.ValidationMaxLength,
                $"Password cannot exceed {_authOptions.PasswordMaxLength} characters.",
                nameof(RegisterRequest.Password));
        }

        return null;
    }

    private static ApplicationResult<AuthTokenResponse> InvalidCredentials()
    {
        return ApplicationResult<AuthTokenResponse>.Failure(
            ApplicationResultStatus.Unauthorized,
            ErrorCodes.AuthInvalidCredentials,
            "Email/username or password is incorrect.");
    }

    private static ApplicationResult<T>? ValidateUserCanAuthenticate<T>(User user, bool requireEmailConfirmation = true)
    {
        if (requireEmailConfirmation && user.Status == UserStatus.Active && !user.EmailConfirmed)
        {
            return ApplicationResult<T>.Failure(
                ApplicationResultStatus.Forbidden,
                ErrorCodes.AuthEmailNotConfirmed,
                "Email verification is required before signing in.");
        }

        return user.Status switch
        {
            UserStatus.Active => null,
            UserStatus.Locked => ApplicationResult<T>.Failure(
                ApplicationResultStatus.Unauthorized,
                ErrorCodes.AuthUserLocked,
                "User is locked."),
            UserStatus.Deleted => ApplicationResult<T>.Failure(
                ApplicationResultStatus.Unauthorized,
                ErrorCodes.AuthUserDeleted,
                "User is deleted."),
            _ => ApplicationResult<T>.Failure(
                ApplicationResultStatus.Unauthorized,
                ErrorCodes.UserInvalidStatus,
                "User status is invalid.")
        };
    }

    private static bool IsValidUserName(string trimmedUserName)
    {
        return trimmedUserName.Length > 0
            && trimmedUserName.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');
    }

    private static bool IsValidEmail(string email)
    {
        try
        {
            return new MailAddress(email).Address.Equals(email.Trim(), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        {
            return false;
        }
    }

    private static string Normalize(string value)
    {
        return value.Trim().ToUpperInvariant();
    }

    private static string? TrimToMaxLength(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Length <= maxLength ? value : value[..maxLength];
    }
}
