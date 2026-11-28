using System.Text;
using System.Text.Json;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Food;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Food;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.CanManageOwnFoodItems)]
[Route("api/food-roulette")]
public sealed class FoodRouletteController : ApiControllerBase
{
    private const int MaxSpinRequestBodyBytes = 64 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly ICurrentUserService _currentUserService;
    private readonly IFoodService _foodService;

    public FoodRouletteController(
        ICurrentUserService currentUserService,
        IFoodService foodService)
    {
        _currentUserService = currentUserService;
        _foodService = foodService;
    }

    [HttpGet("spins")]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<FoodRouletteSpinHistoryResponse>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<FoodRouletteSpinHistoryResponse>>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<FoodRouletteSpinHistoryResponse>>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<FoodRouletteSpinHistoryResponse>>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<FoodRouletteSpinHistoryResponse>>), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApiResponse<PagedResult<FoodRouletteSpinHistoryResponse>>>> ListSpins(
        [FromQuery] FoodRouletteSpinHistoryQuery query,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<PagedResult<FoodRouletteSpinHistoryResponse>>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _foodService.ListSpinsAsync(userId, query, cancellationToken));
    }

    [HttpPost("spins")]
    [ProducesResponseType(typeof(ApiResponse<FoodRouletteSpinResultResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<FoodRouletteSpinResultResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<FoodRouletteSpinResultResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<FoodRouletteSpinResultResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<FoodRouletteSpinResultResponse>), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ApiResponse<FoodRouletteSpinResultResponse>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<FoodRouletteSpinResultResponse>), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApiResponse<FoodRouletteSpinResultResponse>>> Spin(
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<FoodRouletteSpinResultResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        string? idempotencyKeyHeader = null;
        if (Request.Headers.TryGetValue("Idempotency-Key", out var keyValues))
        {
            if (keyValues.Count > 1)
            {
                return StatusCode(
                    StatusCodes.Status400BadRequest,
                    ApiResponse<FoodRouletteSpinResultResponse>.Failure(
                        "Invalid Idempotency-Key header.",
                        [new ApiError(ErrorCodes.ValidationInvalidFormat, "Multiple Idempotency-Key headers are not allowed.")]));
            }

            idempotencyKeyHeader = keyValues.FirstOrDefault();
        }

        var spinRequest = new SpinFoodRouletteRequest();
        var rawPayloadJson = "{}";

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
            var (bodyReadOk, rawBody, readErrorResult) = await ReadBodyLimitedAsync(Request.Body, cancellationToken);
            if (!bodyReadOk)
            {
                return readErrorResult!;
            }

            if (!string.IsNullOrWhiteSpace(rawBody))
            {
                if (!Request.HasJsonContentType())
                {
                    return StatusCode(
                        StatusCodes.Status400BadRequest,
                        ApiResponse<FoodRouletteSpinResultResponse>.Failure(
                            "Invalid request content type.",
                            [new ApiError(ErrorCodes.CommonInvalidRequest, "Request body must be JSON when provided.")]));
                }

                try
                {
                    var parsed = JsonSerializer.Deserialize<SpinFoodRouletteRequest>(rawBody, JsonOptions);
                    if (parsed is null)
                    {
                        return StatusCode(
                            StatusCodes.Status400BadRequest,
                            ApiResponse<FoodRouletteSpinResultResponse>.Failure(
                                "Invalid request body.",
                                [new ApiError(ErrorCodes.CommonInvalidRequest, "Request body cannot be null.")]));
                    }

                    spinRequest = parsed;
                    rawPayloadJson = rawBody;
                }
                catch (JsonException)
                {
                    return StatusCode(
                        StatusCodes.Status400BadRequest,
                        ApiResponse<FoodRouletteSpinResultResponse>.Failure(
                            "Invalid request body.",
                            [new ApiError(ErrorCodes.CommonInvalidRequest, "Request body is invalid JSON.")]));
                }
            }
        }

        var result = await _foodService.SpinAsync(
            userId,
            idempotencyKeyHeader,
            spinRequest,
            rawPayloadJson,
            cancellationToken);

        if (!result.IsSuccess || result.Value is null)
        {
            var error = result.Error ?? new ApplicationError(ErrorCodes.CommonUnexpectedError, "Unexpected error.");
            return StatusCode(
                MapStatusCode(result.Status),
                ApiResponse<FoodRouletteSpinResultResponse>.Failure(
                    error.Message,
                    [new ApiError(error.Code, error.Message, error.Field, error.Details)]));
        }

        if (result.Value.IsIdempotentReplay)
        {
            Response.Headers["X-Cache-Lookup"] = "HIT-IDEMPOTENT";
            if (!string.IsNullOrWhiteSpace(result.Value.ReplayBodyJson))
            {
                return new ContentResult
                {
                    StatusCode = result.Value.ReplayStatusCode,
                    Content = result.Value.ReplayBodyJson,
                    ContentType = "application/json; charset=utf-8"
                };
            }
        }

        return Ok(ApiResponse<FoodRouletteSpinResultResponse>.Success(result.Value.Result));
    }

    private static async Task<(bool Ok, string RawBody, ActionResult<ApiResponse<FoodRouletteSpinResultResponse>>? Error)> ReadBodyLimitedAsync(
        Stream bodyStream,
        CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        var total = 0;

        while (true)
        {
            var read = await bodyStream.ReadAsync(chunk.AsMemory(0, chunk.Length), cancellationToken);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > MaxSpinRequestBodyBytes)
            {
                var errorResult = new ObjectResult(
                    ApiResponse<FoodRouletteSpinResultResponse>.Failure(
                        "Request body too large.",
                        [new ApiError(ErrorCodes.CommonInvalidRequest, "Request body exceeds maximum allowed size.")]))
                {
                    StatusCode = StatusCodes.Status400BadRequest
                };
                return (false, string.Empty, errorResult);
            }

            buffer.Write(chunk, 0, read);
        }

        return (true, Encoding.UTF8.GetString(buffer.ToArray()), null);
    }
}
