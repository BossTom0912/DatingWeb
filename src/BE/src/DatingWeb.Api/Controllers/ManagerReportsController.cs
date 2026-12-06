using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Reports;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Reports;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.CanManageReports)]
[Route("api/manager/reports")]
public sealed class ManagerReportsController : ApiControllerBase
{
    private readonly ICurrentUserService _currentUserService;
    private readonly IReportService _reportService;

    public ManagerReportsController(ICurrentUserService currentUserService, IReportService reportService)
    {
        _currentUserService = currentUserService;
        _reportService = reportService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<ManagerReportSummaryResponse>>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<PagedResult<ManagerReportSummaryResponse>>>> List(
        [FromQuery] ManagerReportQuery query,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<PagedResult<ManagerReportSummaryResponse>>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _reportService.ListForManagerAsync(userId, query, cancellationToken);
        return ToActionResult(result);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<ManagerReportDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<ManagerReportDetailResponse>), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<ManagerReportDetailResponse>>> GetDetail(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<ManagerReportDetailResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _reportService.GetDetailForManagerAsync(userId, id, cancellationToken);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/assign")]
    [ProducesResponseType(typeof(ApiResponse<ManagerReportDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<ManagerReportDetailResponse>), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<ManagerReportDetailResponse>>> Assign(
        Guid id,
        [FromBody] AssignReportRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<ManagerReportDetailResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _reportService.AssignAsync(userId, id, request, cancellationToken);
        return ToActionResult(result);
    }

    [HttpPost("{id:guid}/notes")]
    [ProducesResponseType(typeof(ApiResponse<ReportNoteResponse>), StatusCodes.Status201Created)]
    public async Task<ActionResult<ApiResponse<ReportNoteResponse>>> AddNote(
        Guid id,
        [FromBody] AddReportNoteRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<ReportNoteResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _reportService.AddNoteAsync(userId, id, request, cancellationToken);
        return ToActionResult(result);
    }

    [HttpPatch("{id:guid}/status")]
    [ProducesResponseType(typeof(ApiResponse<ManagerReportDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<ManagerReportDetailResponse>), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<ManagerReportDetailResponse>>> UpdateStatus(
        Guid id,
        [FromBody] UpdateReportStatusRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<ManagerReportDetailResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _reportService.UpdateStatusAsync(userId, id, request, cancellationToken);
        return ToActionResult(result);
    }

    [Authorize(Policy = AuthPolicies.CanModerateUserContent)]
    [HttpPost("{id:guid}/moderate-target")]
    [ProducesResponseType(typeof(ApiResponse<ManagerReportDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<ManagerReportDetailResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<ManagerReportDetailResponse>), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<ManagerReportDetailResponse>>> ModerateTarget(
        Guid id,
        [FromBody] ModerateReportTargetRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<ManagerReportDetailResponse>(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.");
        }

        var result = await _reportService.ModerateTargetAsync(userId, id, request, cancellationToken);
        return ToActionResult(result);
    }
}
