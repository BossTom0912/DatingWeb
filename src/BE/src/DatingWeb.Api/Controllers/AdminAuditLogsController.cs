using DatingWeb.Application.Admin;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Contracts.Admin;
using DatingWeb.Contracts.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.CanViewAuditLogs)]
[Route("api/admin/audit-logs")]
public sealed class AdminAuditLogsController : ApiControllerBase
{
    private readonly ICurrentUserService _currentUserService;
    private readonly IAdminService _adminService;

    public AdminAuditLogsController(ICurrentUserService currentUserService, IAdminService adminService)
    {
        _currentUserService = currentUserService;
        _adminService = adminService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<AdminAuditLogItemResponse>>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<PagedResult<AdminAuditLogItemResponse>>>> List(
        [FromQuery] AdminAuditLogQuery query,
        CancellationToken cancellationToken)
    {
        var result = await _adminService.ListAuditLogsAsync(query, cancellationToken);
        return ToActionResult(result);
    }

    [HttpGet("export")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> Export(
        [FromQuery] AdminAuditLogQuery query,
        [FromQuery] string format = "csv",
        CancellationToken cancellationToken = default)
    {
        if (_currentUserService.UserId is not { } adminUserId)
        {
            return Unauthorized(ApiResponse<object>.Failure(
                "Access token is invalid.",
                [new ApiError(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.")]));
        }

        var result = await _adminService.ExportAuditLogsAsync(adminUserId, query, format, cancellationToken);
        if (!result.IsSuccess || result.Value is null)
        {
            var error = result.Error ?? new ApplicationError(ErrorCodes.CommonInvalidRequest, "Export failed.");
            return StatusCode(
                MapStatusCode(result.Status),
                ApiResponse<object>.Failure(error.Message, [new ApiError(error.Code, error.Message, error.Field, error.Details)]));
        }

        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, no-store";
        return File(result.Value.Content, result.Value.ContentType, result.Value.FileName);
    }
}
