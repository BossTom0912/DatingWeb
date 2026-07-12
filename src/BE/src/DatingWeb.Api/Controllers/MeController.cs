using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Profile;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Profile;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.CanManageOwnProfile)]
[Route("api/me")]
public sealed class MeController : ApiControllerBase
{
    private readonly ICurrentUserService _currentUserService;
    private readonly IProfileService _profileService;

    public MeController(ICurrentUserService currentUserService, IProfileService profileService)
    {
        _currentUserService = currentUserService;
        _profileService = profileService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<CurrentProfileResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<CurrentProfileResponse>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<CurrentProfileResponse>>> Get(CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<CurrentProfileResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _profileService.GetCurrentProfileAsync(userId, cancellationToken));
    }

    [HttpPut("profile")]
    [ProducesResponseType(typeof(ApiResponse<CurrentProfileResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<CurrentProfileResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<CurrentProfileResponse>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<CurrentProfileResponse>>> UpdateProfile(
        [FromBody] UpdateProfileRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<CurrentProfileResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _profileService.UpdateProfileAsync(userId, request, cancellationToken));
    }

    [HttpPost("aura-id/regenerate")]
    [ProducesResponseType(typeof(ApiResponse<AuraIdResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<AuraIdResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<AuraIdResponse>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<AuraIdResponse>>> RegenerateAuraId(CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<AuraIdResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _profileService.RegenerateAuraIdAsync(userId, cancellationToken));
    }
}
