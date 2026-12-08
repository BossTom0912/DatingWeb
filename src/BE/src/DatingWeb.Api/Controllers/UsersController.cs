using DatingWeb.Api.Options;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Profile;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Profile;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.CanManageOwnCouple)]
[Route("api/users")]
public sealed class UsersController : ApiControllerBase
{
    private readonly ICurrentUserService _currentUserService;
    private readonly IProfileService _profileService;

    public UsersController(ICurrentUserService currentUserService, IProfileService profileService)
    {
        _currentUserService = currentUserService;
        _profileService = profileService;
    }

    [EnableRateLimiting(RateLimitingPolicies.AuraLookup)]
    [HttpGet("by-aura/{auraId}")]
    [ProducesResponseType(typeof(ApiResponse<AuraLookupResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<AuraLookupResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<AuraLookupResponse>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<ApiResponse<AuraLookupResponse>>> LookupByAuraId(
        string auraId,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<AuraLookupResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _profileService.LookupByAuraIdAsync(userId, auraId, cancellationToken));
    }
}
