using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Couples;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Couples;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.CanManageOwnCouple)]
[Route("api/couples")]
public sealed class CouplesController : ApiControllerBase
{
    private readonly ICurrentUserService _currentUserService;
    private readonly ICoupleService _coupleService;

    public CouplesController(
        ICurrentUserService currentUserService,
        ICoupleService coupleService)
    {
        _currentUserService = currentUserService;
        _coupleService = coupleService;
    }

    [HttpGet("current")]
    [ProducesResponseType(typeof(ApiResponse<CurrentCoupleResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<CurrentCoupleResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<CurrentCoupleResponse>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<CurrentCoupleResponse>>> GetCurrent(CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<CurrentCoupleResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _coupleService.GetCurrentAsync(userId, cancellationToken));
    }
}
