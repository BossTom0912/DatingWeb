using DatingWeb.Api.Options;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Contracts.Auth;
using DatingWeb.Contracts.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController : ControllerBase
{
    private readonly IAuthService _authService;
    private readonly ICurrentUserService _currentUserService;

    public AuthController(IAuthService authService, ICurrentUserService currentUserService)
    {
        _authService = authService;
        _currentUserService = currentUserService;
    }

    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingPolicies.AuthOtp)]
    [HttpPost("register")]
    [ProducesResponseType(typeof(ApiResponse<EmailVerificationDispatchResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<EmailVerificationDispatchResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<EmailVerificationDispatchResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<ApiResponse<EmailVerificationDispatchResponse>>> Register(
        [FromBody] RegisterRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _authService.RegisterAsync(request, cancellationToken);
        return ToActionResult(result);
    }

    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingPolicies.AuthOtp)]
    [HttpPost("verify-email")]
    [ProducesResponseType(typeof(ApiResponse<AuthTokenResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<AuthTokenResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<AuthTokenResponse>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<ApiResponse<AuthTokenResponse>>> VerifyEmail(
        [FromBody] VerifyEmailRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _authService.VerifyEmailAsync(
            request,
            Request.Headers.UserAgent.ToString(),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);

        return ToActionResult(result);
    }

    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingPolicies.AuthOtp)]
    [HttpPost("resend-email-verification")]
    [ProducesResponseType(typeof(ApiResponse<EmailVerificationDispatchResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<EmailVerificationDispatchResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<EmailVerificationDispatchResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<ApiResponse<EmailVerificationDispatchResponse>>> ResendEmailVerification(
        [FromBody] ResendEmailVerificationRequest request,
        CancellationToken cancellationToken)
    {
        return ToActionResult(await _authService.ResendEmailVerificationAsync(request, cancellationToken));
    }

    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingPolicies.AuthLogin)]
    [HttpPost("login")]
    [ProducesResponseType(typeof(ApiResponse<AuthTokenResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<AuthTokenResponse>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<ApiResponse<AuthTokenResponse>>> Login(
        [FromBody] LoginRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _authService.LoginAsync(
            request,
            Request.Headers.UserAgent.ToString(),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);

        return ToActionResult(result);
    }

    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingPolicies.AuthLogin)]
    [HttpPost("refresh")]
    [ProducesResponseType(typeof(ApiResponse<AuthTokenResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<AuthTokenResponse>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<AuthTokenResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<ApiResponse<AuthTokenResponse>>> Refresh(
        [FromBody] RefreshTokenRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _authService.RefreshAsync(
            request,
            Request.Headers.UserAgent.ToString(),
            HttpContext.Connection.RemoteIpAddress?.ToString(),
            cancellationToken);

        return ToActionResult(result);
    }

    [Authorize]
    [HttpPost("logout")]
    [ProducesResponseType(typeof(ApiResponse<LogoutResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<LogoutResponse>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<LogoutResponse>>> Logout(
        [FromBody] LogoutRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<LogoutResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        var result = await _authService.LogoutAsync(userId, request, cancellationToken);
        return ToActionResult(result);
    }

    [Authorize]
    [HttpPost("logout-all")]
    [ProducesResponseType(typeof(ApiResponse<LogoutAllResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<LogoutAllResponse>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<LogoutAllResponse>>> LogoutAll(CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<LogoutAllResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        var result = await _authService.LogoutAllAsync(userId, cancellationToken);
        return ToActionResult(result);
    }

    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingPolicies.AuthOtp)]
    [HttpPost("forgot-password")]
    [ProducesResponseType(typeof(ApiResponse<PasswordResetDispatchResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<PasswordResetDispatchResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ApiResponse<PasswordResetDispatchResponse>), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<ApiResponse<PasswordResetDispatchResponse>>> ForgotPassword(
        [FromBody] ForgotPasswordRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _authService.ForgotPasswordAsync(request, cancellationToken);
        return ToActionResult(result);
    }

    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingPolicies.AuthOtp)]
    [HttpPost("reset-password")]
    [ProducesResponseType(typeof(ApiResponse<PasswordResetResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<PasswordResetResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<ApiResponse<PasswordResetResponse>>> ResetPassword(
        [FromBody] ResetPasswordRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _authService.ResetPasswordAsync(request, cancellationToken);
        return ToActionResult(result);
    }

    [Authorize]
    [HttpPost("change-password")]
    [ProducesResponseType(typeof(ApiResponse<ChangePasswordResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<ChangePasswordResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<ChangePasswordResponse>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<ChangePasswordResponse>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<ChangePasswordResponse>), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<ChangePasswordResponse>>> ChangePassword(
        [FromBody] ChangePasswordRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<ChangePasswordResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        var result = await _authService.ChangePasswordAsync(userId, request, cancellationToken);
        return ToActionResult(result);
    }

    [Authorize]
    [HttpGet("me")]
    [ProducesResponseType(typeof(ApiResponse<CurrentUserResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<CurrentUserResponse>), StatusCodes.Status401Unauthorized)]
    public ActionResult<ApiResponse<CurrentUserResponse>> Me()
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<CurrentUserResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        var response = new CurrentUserResponse(
            userId,
            _currentUserService.Email,
            _currentUserService.UserName,
            _currentUserService.Roles,
            _currentUserService.Permissions);

        return Ok(ApiResponse<CurrentUserResponse>.Success(response));
    }

    private ActionResult<ApiResponse<T>> ToActionResult<T>(ApplicationResult<T> result)
    {
        if (result.IsSuccess && result.Value is not null)
        {
            var response = ApiResponse<T>.Success(result.Value);
            return result.Status == ApplicationResultStatus.Created
                ? StatusCode(StatusCodes.Status201Created, response)
                : Ok(response);
        }

        var error = result.Error ?? new ApplicationError(
            ErrorCodes.CommonUnexpectedError,
            "Unexpected error.");

        var failure = ApiResponse<T>.Failure(
            error.Message,
            [new ApiError(error.Code, error.Message, error.Field, error.Details)]);

        return StatusCode(MapStatusCode(result.Status), failure);
    }

    private ActionResult<ApiResponse<T>> UnauthorizedFailure<T>(string code, string message)
    {
        var failure = ApiResponse<T>.Failure(
            message,
            [new ApiError(code, message)]);

        return Unauthorized(failure);
    }

    private static int MapStatusCode(ApplicationResultStatus status)
    {
        return status switch
        {
            ApplicationResultStatus.Created => StatusCodes.Status201Created,
            ApplicationResultStatus.ValidationError => StatusCodes.Status400BadRequest,
            ApplicationResultStatus.Unauthorized => StatusCodes.Status401Unauthorized,
            ApplicationResultStatus.Forbidden => StatusCodes.Status403Forbidden,
            ApplicationResultStatus.NotFound => StatusCodes.Status404NotFound,
            ApplicationResultStatus.Conflict => StatusCodes.Status409Conflict,
            ApplicationResultStatus.ServiceUnavailable => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status500InternalServerError
        };
    }
}
