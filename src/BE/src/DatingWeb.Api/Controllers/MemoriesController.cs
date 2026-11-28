using System.Text.Json;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Memories;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Memories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.CanManageOwnMemories)]
[Route("api/memories")]
public sealed class MemoriesController : ApiControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly ICurrentUserService _currentUserService;
    private readonly IMemoryService _memoryService;

    public MemoriesController(
        ICurrentUserService currentUserService,
        IMemoryService memoryService)
    {
        _currentUserService = currentUserService;
        _memoryService = memoryService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<MemorySummaryResponse>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<MemorySummaryResponse>>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<MemorySummaryResponse>>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<MemorySummaryResponse>>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<PagedResult<MemorySummaryResponse>>>> List(
        [FromQuery] MemoryQuery query,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<PagedResult<MemorySummaryResponse>>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _memoryService.ListAsync(userId, query, cancellationToken));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<MemoryDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<MemoryDetailResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<MemoryDetailResponse>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<MemoryDetailResponse>>> GetById(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<MemoryDetailResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _memoryService.GetByIdAsync(userId, id, cancellationToken));
    }

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<MemoryDetailResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<MemoryDetailResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<MemoryDetailResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<MemoryDetailResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<MemoryDetailResponse>), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ApiResponse<MemoryDetailResponse>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<MemoryDetailResponse>>> Create(
        [FromBody] CreateMemoryRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<MemoryDetailResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _memoryService.CreateAsync(userId, request, cancellationToken));
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<MemoryDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<MemoryDetailResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<MemoryDetailResponse>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<MemoryDetailResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<MemoryDetailResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<MemoryDetailResponse>), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ApiResponse<MemoryDetailResponse>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<MemoryDetailResponse>>> Update(
        Guid id,
        [FromBody] UpdateMemoryRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<MemoryDetailResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _memoryService.UpdateAsync(userId, id, request, cancellationToken));
    }

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return Unauthorized(ApiResponse<object>.Failure(
                "Access token is invalid.",
                [new ApiError(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.")]));
        }

        return ToNoContentResult(await _memoryService.DeleteAsync(userId, id, cancellationToken));
    }

    [HttpPost("{id:guid}/favorite")]
    [ProducesResponseType(typeof(ApiResponse<MemoryDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<MemoryDetailResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<MemoryDetailResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<MemoryDetailResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<MemoryDetailResponse>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<MemoryDetailResponse>>> ToggleFavorite(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<MemoryDetailResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        FavoriteMemoryRequest? favoriteRequest = null;
        var bodyDetection = HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>();
        var canHaveBody = bodyDetection is not null
            ? bodyDetection.CanHaveBody
            : Request.ContentLength != 0
              && (Request.ContentLength is > 0
                  || Request.Headers.ContainsKey("Transfer-Encoding")
                  || Request.Body is { CanSeek: true, Length: > 0 }
                  || (Request.Body != Stream.Null && !Request.Body.CanSeek));

        if (canHaveBody)
        {
            if (!Request.HasJsonContentType())
            {
                return StatusCode(
                    StatusCodes.Status400BadRequest,
                    ApiResponse<MemoryDetailResponse>.Failure(
                        "Invalid request content type.",
                        [new ApiError(ErrorCodes.CommonInvalidRequest, "Request body must be JSON when provided.")]));
            }

            try
            {
                favoriteRequest = await JsonSerializer.DeserializeAsync<FavoriteMemoryRequest>(
                    Request.Body,
                    JsonOptions,
                    cancellationToken);
            }
            catch (JsonException)
            {
                return StatusCode(
                    StatusCodes.Status400BadRequest,
                    ApiResponse<MemoryDetailResponse>.Failure(
                        "Invalid request body.",
                        [new ApiError(ErrorCodes.CommonInvalidRequest, "Request body is invalid JSON.")]));
            }
        }

        return ToActionResult(await _memoryService.ToggleFavoriteAsync(userId, id, favoriteRequest, cancellationToken));
    }
}
