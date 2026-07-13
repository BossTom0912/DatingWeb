using System.Data;
using System.Net.Mail;
using System.Security.Cryptography;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Profile;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.Contracts.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DatingWeb.Infrastructure.Auth;

public sealed class AuthService : IAuthService
{
    private readonly DatingWebDbContext _dbContext;
    private readonly IPasswordHashService _passwordHashService;
    private readonly ITokenService _tokenService;
    private readonly IAuraIdGenerator _auraIdGenerator;
    private readonly JwtOptions _jwtOptions;
    private readonly AuthOptions _authOptions;
    private readonly EmailVerificationOptions _emailVerificationOptions;
    private readonly IEmailSender _emailSender;
    private readonly IPasswordHasher<PendingRegistration> _pendingRegistrationHasher;

    public AuthService(
        DatingWebDbContext dbContext,
        IPasswordHashService passwordHashService,
        ITokenService tokenService,
        IAuraIdGenerator auraIdGenerator,
        IOptions<JwtOptions> jwtOptions,
        IOptions<AuthOptions> authOptions,
        IOptions<EmailVerificationOptions> emailVerificationOptions,
        IEmailSender emailSender,
        IPasswordHasher<PendingRegistration> pendingRegistrationHasher)
    {
        _dbContext = dbContext;
        _passwordHashService = passwordHashService;
        _tokenService = tokenService;
        _auraIdGenerator = auraIdGenerator;
        _jwtOptions = jwtOptions.Value;
        _authOptions = authOptions.Value;
        _emailVerificationOptions = emailVerificationOptions.Value;
        _emailSender = emailSender;
        _pendingRegistrationHasher = pendingRegistrationHasher;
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

        await _dbContext.PendingRegistrations
            .Where(registration => registration.ExpiresAt <= DateTime.UtcNow)
            .ExecuteDeleteAsync(cancellationToken);

        var existingEmailUser = await _dbContext.Users.SingleOrDefaultAsync(
            user => user.NormalizedEmail == normalizedEmail && !user.IsDeleted,
            cancellationToken);
        if (existingEmailUser?.EmailConfirmed == true)
        {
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
            return ApplicationResult<EmailVerificationDispatchResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.UserUsernameAlreadyExists,
                "Username is already registered.",
                nameof(RegisterRequest.UserName));
        }

        var existingPendingRegistration = await _dbContext.PendingRegistrations
            .SingleOrDefaultAsync(registration => registration.NormalizedEmail == normalizedEmail, cancellationToken);

        if (existingPendingRegistration is not null)
        {
            return ApplicationResult<EmailVerificationDispatchResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.AuthEmailOtpResendTooSoon,
                "A verification code was already sent. Enter it or wait before requesting another code.",
                nameof(RegisterRequest.Email));
        }

        if (await _dbContext.PendingRegistrations.AnyAsync(
                registration => registration.NormalizedUserName == normalizedUserName,
                cancellationToken))
        {
            return ApplicationResult<EmailVerificationDispatchResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.UserUsernameAlreadyExists,
                "Username is being verified by another registration.",
                nameof(RegisterRequest.UserName));
        }

        var now = DateTime.UtcNow;
        if (existingEmailUser is not null)
        {
            existingEmailUser.DiscardUnconfirmedRegistration(now);
        }

        if (existingUserNameUser is not null && existingUserNameUser.Id != existingEmailUser?.Id)
        {
            existingUserNameUser.DiscardUnconfirmedRegistration(now);
        }

        var passwordHashSubject = User.Create(email, normalizedEmail, userName, normalizedUserName, string.Empty, now);
        var code = GenerateVerificationCode(_emailVerificationOptions.CodeLength);
        var expiresAt = now.AddMinutes(_emailVerificationOptions.CodeExpiryMinutes);
        var pendingRegistration = PendingRegistration.Create(
            email,
            normalizedEmail,
            userName,
            normalizedUserName,
            displayName,
            _passwordHashService.HashPassword(passwordHashSubject, request.Password),
            string.Empty,
            expiresAt,
            now);
        pendingRegistration.ReplaceVerificationCode(
            _pendingRegistrationHasher.HashPassword(pendingRegistration, code),
            expiresAt,
            now);

        _dbContext.PendingRegistrations.Add(pendingRegistration);
        await _dbContext.SaveChangesAsync(cancellationToken);

        try
        {
            await _emailSender.SendEmailVerificationCodeAsync(email, displayName, code, expiresAt, cancellationToken);
        }
        catch
        {
            _dbContext.PendingRegistrations.Remove(pendingRegistration);
            await _dbContext.SaveChangesAsync(cancellationToken);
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
        if (string.IsNullOrWhiteSpace(request.Email) || !IsValidEmail(request.Email))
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

        var pendingRegistration = await _dbContext.PendingRegistrations.SingleOrDefaultAsync(
            candidate => candidate.NormalizedEmail == Normalize(request.Email),
            cancellationToken);

        if (pendingRegistration is null)
        {
            return ApplicationResult<AuthTokenResponse>.Failure(
                ApplicationResultStatus.Unauthorized,
                ErrorCodes.AuthEmailOtpInvalid,
                "Verification code is invalid.");
        }

        var now = DateTime.UtcNow;
        if (pendingRegistration.ExpiresAt <= now)
        {
            _dbContext.PendingRegistrations.Remove(pendingRegistration);
            await _dbContext.SaveChangesAsync(cancellationToken);

            return ApplicationResult<AuthTokenResponse>.Failure(
                ApplicationResultStatus.Unauthorized,
                ErrorCodes.AuthEmailOtpExpired,
                "Verification code has expired. Request a new code.");
        }

        if (pendingRegistration.FailedAttemptCount >= _emailVerificationOptions.MaxFailedAttempts)
        {
            _dbContext.PendingRegistrations.Remove(pendingRegistration);
            await _dbContext.SaveChangesAsync(cancellationToken);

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

            return ApplicationResult<AuthTokenResponse>.Failure(
                ApplicationResultStatus.Unauthorized,
                ErrorCodes.AuthEmailOtpInvalid,
                "Verification code is invalid.",
                nameof(VerifyEmailRequest.Code));
        }

        var userRole = await _dbContext.Roles
            .AsNoTracking()
            .SingleOrDefaultAsync(role => role.Code == AuthRoles.User, cancellationToken);
        if (userRole is null)
        {
            return ApplicationResult<AuthTokenResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.AuthRoleRequired,
                "USER role seed is missing.");
        }

        var auraId = await _auraIdGenerator.GenerateUniqueAuraIdAsync(cancellationToken);
        if (auraId is null)
        {
            return ApplicationResult<AuthTokenResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.ProfileAuraIdAlreadyExists,
                "Could not generate a unique Aura ID.");
        }

        var user = User.Create(
            pendingRegistration.Email,
            pendingRegistration.NormalizedEmail,
            pendingRegistration.UserName,
            pendingRegistration.NormalizedUserName,
            pendingRegistration.PasswordHash,
            now);
        user.ConfirmEmail(now);
        var profile = UserProfile.Create(user.Id, pendingRegistration.DisplayName, auraId, now);
        var roleAssignment = UserRole.Create(user.Id, userRole.Id, assignedByUserId: null, now);
        var notificationSetting = NotificationSetting.Create(user.Id);

        _dbContext.Users.Add(user);
        _dbContext.UserProfiles.Add(profile);
        _dbContext.UserRoles.Add(roleAssignment);
        _dbContext.NotificationSettings.Add(notificationSetting);
        _dbContext.PendingRegistrations.Remove(pendingRegistration);
        await _dbContext.SaveChangesAsync(cancellationToken);

        var response = await CreateTokenResponseAsync(user, deviceInfo, ipAddress, now, cancellationToken);
        user.RecordLogin(now);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return ApplicationResult<AuthTokenResponse>.Success(response);
    }

    public async Task<ApplicationResult<EmailVerificationDispatchResponse>> ResendEmailVerificationAsync(
        ResendEmailVerificationRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || !IsValidEmail(request.Email))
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

        var pendingRegistration = await _dbContext.PendingRegistrations.SingleOrDefaultAsync(
            candidate => candidate.NormalizedEmail == Normalize(request.Email),
            cancellationToken);

        if (pendingRegistration is null)
        {
            return ApplicationResult<EmailVerificationDispatchResponse>.Failure(
                ApplicationResultStatus.Unauthorized,
                ErrorCodes.AuthEmailOtpExpired,
                "The verification code has expired. Register again to request a new code.");
        }

        var now = DateTime.UtcNow;
        if (pendingRegistration.ExpiresAt <= now)
        {
            _dbContext.PendingRegistrations.Remove(pendingRegistration);
            await _dbContext.SaveChangesAsync(cancellationToken);
            return ApplicationResult<EmailVerificationDispatchResponse>.Failure(
                ApplicationResultStatus.Unauthorized,
                ErrorCodes.AuthEmailOtpExpired,
                "The verification code has expired. Register again to request a new code.");
        }

        if (pendingRegistration.LastCodeSentAt.AddSeconds(_emailVerificationOptions.ResendCooldownSeconds) > now)
        {
            return ApplicationResult<EmailVerificationDispatchResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.AuthEmailOtpResendTooSoon,
                "Please wait before requesting another verification code.");
        }

        var code = GenerateVerificationCode(_emailVerificationOptions.CodeLength);
        var expiresAt = now.AddMinutes(_emailVerificationOptions.CodeExpiryMinutes);
        pendingRegistration.ReplaceVerificationCode(
            _pendingRegistrationHasher.HashPassword(pendingRegistration, code),
            expiresAt,
            now);
        await _dbContext.SaveChangesAsync(cancellationToken);

        try
        {
            await _emailSender.SendEmailVerificationCodeAsync(
                pendingRegistration.Email,
                pendingRegistration.DisplayName,
                code,
                expiresAt,
                cancellationToken);
        }
        catch
        {
            return ApplicationResult<EmailVerificationDispatchResponse>.Failure(
                ApplicationResultStatus.ServiceUnavailable,
                ErrorCodes.AuthEmailDeliveryUnavailable,
                "Could not deliver the verification email. Check SMTP configuration and try again.");
        }

        return ApplicationResult<EmailVerificationDispatchResponse>.Success(
            new EmailVerificationDispatchResponse(pendingRegistration.Email, expiresAt));
    }

    public async Task<ApplicationResult<AuthTokenResponse>> LoginAsync(
        LoginRequest request,
        string? deviceInfo,
        string? ipAddress,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Login) || string.IsNullOrWhiteSpace(request.Password))
        {
            return InvalidCredentials();
        }

        var normalizedLogin = Normalize(request.Login);
        var user = await _dbContext.Users
            .SingleOrDefaultAsync(
                candidate => !candidate.IsDeleted
                    && (candidate.NormalizedEmail == normalizedLogin || candidate.NormalizedUserName == normalizedLogin),
                cancellationToken);

        if (user is null || !_passwordHashService.VerifyPassword(user, user.PasswordHash, request.Password))
        {
            return InvalidCredentials();
        }

        var statusError = ValidateUserCanAuthenticate<AuthTokenResponse>(user);
        if (statusError is not null)
        {
            return statusError;
        }

        var now = DateTime.UtcNow;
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

        await using var transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        var tokenHash = _tokenService.HashRefreshToken(request.RefreshToken);
        var refreshToken = await _dbContext.RefreshTokens
            .SingleOrDefaultAsync(token => token.TokenHash == tokenHash, cancellationToken);

        if (refreshToken is null)
        {
            return ApplicationResult<AuthTokenResponse>.Failure(
                ApplicationResultStatus.Unauthorized,
                ErrorCodes.AuthRefreshTokenInvalid,
                "Refresh token is invalid.",
                nameof(RefreshTokenRequest.RefreshToken));
        }

        var now = DateTime.UtcNow;
        if (refreshToken.IsRevoked())
        {
            await RevokeAllActiveTokensAsync(refreshToken.UserId, now, cancellationToken);
            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return ApplicationResult<AuthTokenResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.AuthRefreshTokenReused,
                "Refresh token was already used and has been revoked.",
                nameof(RefreshTokenRequest.RefreshToken));
        }

        if (refreshToken.IsExpired(now))
        {
            refreshToken.Revoke(now);
            await _dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return ApplicationResult<AuthTokenResponse>.Failure(
                ApplicationResultStatus.Unauthorized,
                ErrorCodes.AuthRefreshTokenExpired,
                "Refresh token has expired.",
                nameof(RefreshTokenRequest.RefreshToken));
        }

        var user = await _dbContext.Users
            .SingleOrDefaultAsync(candidate => candidate.Id == refreshToken.UserId && !candidate.IsDeleted, cancellationToken);

        if (user is null)
        {
            return ApplicationResult<AuthTokenResponse>.Failure(
                ApplicationResultStatus.Unauthorized,
                ErrorCodes.AuthRefreshTokenInvalid,
                "Refresh token is invalid.",
                nameof(RefreshTokenRequest.RefreshToken));
        }

        var statusError = ValidateUserCanAuthenticate<AuthTokenResponse>(user);
        if (statusError is not null)
        {
            return statusError;
        }

        refreshToken.Revoke(now);
        var response = await CreateTokenResponseAsync(user, deviceInfo, ipAddress, now, cancellationToken);

        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return ApplicationResult<AuthTokenResponse>.Success(response);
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
            refreshToken.Revoke(DateTime.UtcNow);
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        return ApplicationResult<LogoutResponse>.Success(new LogoutResponse(true));
    }

    public async Task<ApplicationResult<LogoutAllResponse>> LogoutAllAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        var revokedCount = await RevokeAllActiveTokensAsync(userId, DateTime.UtcNow, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return ApplicationResult<LogoutAllResponse>.Success(new LogoutAllResponse(revokedCount));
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
        var accessToken = _tokenService.GenerateAccessToken(user, profile?.DisplayName, roles, permissions);
        var rawRefreshToken = _tokenService.GenerateRefreshToken();
        var refreshTokenHash = _tokenService.HashRefreshToken(rawRefreshToken);
        var refreshToken = RefreshToken.Create(
            user.Id,
            refreshTokenHash,
            now.AddDays(_jwtOptions.RefreshTokenDays),
            TrimToMaxLength(deviceInfo, 300),
            TrimToMaxLength(ipAddress, 64),
            now);

        _dbContext.RefreshTokens.Add(refreshToken);

        return new AuthTokenResponse(
            accessToken.AccessToken,
            rawRefreshToken,
            accessToken.ExpiresAt,
            new AuthUserResponse(user.Id, user.Email, user.UserName, profile?.DisplayName, roles));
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

    private async Task<int> RevokeAllActiveTokensAsync(
        Guid userId,
        DateTime revokedAt,
        CancellationToken cancellationToken)
    {
        var activeTokens = await _dbContext.RefreshTokens
            .Where(token => token.UserId == userId && token.RevokedAt == null)
            .ToListAsync(cancellationToken);

        foreach (var token in activeTokens)
        {
            token.Revoke(revokedAt);
        }

        return activeTokens.Count;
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
            "Email delivery is not configured. Complete EmailVerification SMTP settings in appsettings.Local.json.");
    }

    private ApplicationError? ValidateRegisterRequest(RegisterRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Email))
        {
            return new ApplicationError(ErrorCodes.ValidationRequired, "Email is required.", nameof(RegisterRequest.Email));
        }

        if (!IsValidEmail(request.Email))
        {
            return new ApplicationError(ErrorCodes.ValidationInvalidFormat, "Email format is invalid.", nameof(RegisterRequest.Email));
        }

        if (string.IsNullOrWhiteSpace(request.UserName))
        {
            return new ApplicationError(ErrorCodes.ValidationRequired, "Username is required.", nameof(RegisterRequest.UserName));
        }

        if (string.IsNullOrWhiteSpace(request.DisplayName))
        {
            return new ApplicationError(ErrorCodes.ValidationRequired, "Display name is required.", nameof(RegisterRequest.DisplayName));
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

    private static bool IsValidEmail(string email)
    {
        try
        {
            return new MailAddress(email).Address.Equals(email.Trim(), StringComparison.OrdinalIgnoreCase);
        }
        catch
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
