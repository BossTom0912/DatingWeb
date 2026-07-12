using DatingWeb.Application.Common;
using DatingWeb.Contracts.Common;
using Microsoft.AspNetCore.Mvc;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Route("api/health")]
public sealed class HealthController : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<HealthCheckResponse>), StatusCodes.Status200OK)]
    public ActionResult<ApiResponse<HealthCheckResponse>> Get()
    {
        var response = new HealthCheckResponse(
            ApplicationAssemblyReference.Assembly.GetName().Name ?? "DatingWeb.Application",
            DateTimeOffset.UtcNow);

        return Ok(ApiResponse<HealthCheckResponse>.Success(response));
    }
}
