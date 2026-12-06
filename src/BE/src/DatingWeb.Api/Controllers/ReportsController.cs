using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Reports;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Reports;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.CanCreateReport)]
[Route("api/reports")]
public sealed class ReportsController : ApiControllerBase
{
    private readonly ICurrentUserService _currentUserService;
    private readonly IReportService _reportService;

    public ReportsController(ICurrentUserService currentUserService, IReportService reportService)
    {
        _currentUserService = currentUserService;
        _reportService = reportService;
    }

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<UserReportDetailResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<UserReportDetailResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<UserReportDetailResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<UserReportDetailResponse>), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<UserReportDetailResponse>>> Create(
        [FromBody] CreateReportRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<UserReportDetailResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _reportService.CreateAsync(userId, request, cancellationToken);
        return ToActionResult(result);
    }

    [HttpGet("my")]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<UserReportSummaryResponse>>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<PagedResult<UserReportSummaryResponse>>>> ListMy(
        [FromQuery] UserReportQuery query,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<PagedResult<UserReportSummaryResponse>>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _reportService.ListMyAsync(userId, query, cancellationToken);
        return ToActionResult(result);
    }

    [HttpGet("my/{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<UserReportDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<UserReportDetailResponse>), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<UserReportDetailResponse>>> GetMyById(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<UserReportDetailResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _reportService.GetMyByIdAsync(userId, id, cancellationToken);
        return ToActionResult(result);
    }
}
