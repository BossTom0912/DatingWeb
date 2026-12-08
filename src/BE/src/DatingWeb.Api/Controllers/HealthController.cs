using DatingWeb.Api.Services;
using DatingWeb.Application.Common;
using DatingWeb.Contracts.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Route("api/health")]
public sealed class HealthController : ControllerBase
{
    [AllowAnonymous]
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<HealthCheckResponse>), StatusCodes.Status200OK)]
    public ActionResult<ApiResponse<HealthCheckResponse>> Get()
    {
        var response = new HealthCheckResponse(
            ApplicationAssemblyReference.Assembly.GetName().Name ?? "DatingWeb.Application",
            DateTimeOffset.UtcNow);

        return Ok(ApiResponse<HealthCheckResponse>.Success(response));
    }

    [AllowAnonymous]
    [HttpGet("ready")]
    [ProducesResponseType(typeof(ApiResponse<ReadinessHealthResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<ReadinessHealthResponse>), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<ApiResponse<ReadinessHealthResponse>>> GetReady(
        [FromServices] IReadinessHealthService readinessHealthService,
        CancellationToken cancellationToken)
    {
        var (isReady, payload) = await readinessHealthService.CheckReadinessAsync(cancellationToken);
        if (isReady)
        {
            return Ok(ApiResponse<ReadinessHealthResponse>.Success(payload));
        }

        const string message = "Service is not ready.";
        var unavailableResponse = new ApiResponse<ReadinessHealthResponse>(
            false,
            message,
            payload,
            [new ApiError(ErrorCodes.CommonServiceUnavailable, message)]);

        return StatusCode(StatusCodes.Status503ServiceUnavailable, unavailableResponse);
    }
}
