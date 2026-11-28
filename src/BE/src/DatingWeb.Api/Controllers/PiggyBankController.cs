using System.Text;
using System.Text.Json;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.PiggyBank;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.PiggyBank;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.CanManageOwnPiggyBank)]
[Route("api/piggy-bank")]
public sealed class PiggyBankController : ApiControllerBase
{
    private const int MaxTransactionBodyBytes = 64 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly ICurrentUserService _currentUserService;
    private readonly IPiggyBankService _piggyBankService;

    public PiggyBankController(
        ICurrentUserService currentUserService,
        IPiggyBankService piggyBankService)
    {
        _currentUserService = currentUserService;
        _piggyBankService = piggyBankService;
    }

    [HttpGet("goals")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<PiggyBankGoalSummaryResponse>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<PiggyBankGoalSummaryResponse>>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<PiggyBankGoalSummaryResponse>>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<PiggyBankGoalSummaryResponse>>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<PiggyBankGoalSummaryResponse>>), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PiggyBankGoalSummaryResponse>>>> ListGoals(
        [FromQuery] PiggyBankGoalQuery query,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<IReadOnlyList<PiggyBankGoalSummaryResponse>>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _piggyBankService.ListGoalsAsync(userId, query, cancellationToken));
    }

    [HttpGet("goals/{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankGoalDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankGoalDetailResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankGoalDetailResponse>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankGoalDetailResponse>), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApiResponse<PiggyBankGoalDetailResponse>>> GetGoalById(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<PiggyBankGoalDetailResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _piggyBankService.GetGoalByIdAsync(userId, id, cancellationToken));
    }

    [HttpPost("goals")]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankGoalDetailResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankGoalDetailResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankGoalDetailResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankGoalDetailResponse>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankGoalDetailResponse>), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApiResponse<PiggyBankGoalDetailResponse>>> CreateGoal(
        [FromBody] CreatePiggyBankGoalRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<PiggyBankGoalDetailResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _piggyBankService.CreateGoalAsync(userId, request, cancellationToken));
    }

    [HttpPut("goals/{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankGoalDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankGoalDetailResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankGoalDetailResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankGoalDetailResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankGoalDetailResponse>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankGoalDetailResponse>), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApiResponse<PiggyBankGoalDetailResponse>>> UpdateGoal(
        Guid id,
        [FromBody] UpdatePiggyBankGoalRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<PiggyBankGoalDetailResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _piggyBankService.UpdateGoalAsync(userId, id, request, cancellationToken));
    }

    [HttpPost("goals/{id:guid}/archive")]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankGoalDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankGoalDetailResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankGoalDetailResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankGoalDetailResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankGoalDetailResponse>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankGoalDetailResponse>), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApiResponse<PiggyBankGoalDetailResponse>>> ArchiveGoal(
        Guid id,
        [FromBody] ArchivePiggyBankGoalRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<PiggyBankGoalDetailResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _piggyBankService.ArchiveGoalAsync(userId, id, request, cancellationToken));
    }

    [HttpGet("goals/{id:guid}/transactions")]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<PiggyBankTransactionResponse>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<PiggyBankTransactionResponse>>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<PiggyBankTransactionResponse>>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<PiggyBankTransactionResponse>>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<PiggyBankTransactionResponse>>), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApiResponse<PagedResult<PiggyBankTransactionResponse>>>> ListTransactions(
        Guid id,
        [FromQuery] PiggyBankTransactionQuery query,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<PagedResult<PiggyBankTransactionResponse>>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _piggyBankService.ListTransactionsAsync(userId, id, query, cancellationToken));
    }

    [HttpPost("goals/{id:guid}/transactions")]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankTransactionResultResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankTransactionResultResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankTransactionResultResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankTransactionResultResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankTransactionResultResponse>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<PiggyBankTransactionResultResponse>), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApiResponse<PiggyBankTransactionResultResponse>>> CreateTransaction(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<PiggyBankTransactionResultResponse>(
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
                    ApiResponse<PiggyBankTransactionResultResponse>.Failure(
                        "Invalid Idempotency-Key header.",
                        [new ApiError(ErrorCodes.ValidationInvalidFormat, "Multiple Idempotency-Key headers are not allowed.")]));
            }

            idempotencyKeyHeader = keyValues.FirstOrDefault();
        }

        var bodyDetection = HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>();
        var canHaveBody = bodyDetection is not null
            ? bodyDetection.CanHaveBody
            : Request.ContentLength != 0
              && (Request.ContentLength is > 0
                  || Request.Headers.ContainsKey("Transfer-Encoding")
                  || Request.Body is { CanSeek: true, Length: > 0 }
                  || (Request.Body != Stream.Null && !Request.Body.CanSeek));

        if (!canHaveBody)
        {
            return BadRequestFailure(ErrorCodes.CommonInvalidRequest, "Request body is required.");
        }

        var (bodyReadOk, rawBody, readErrorResult) = await ReadBodyLimitedAsync(Request.Body, cancellationToken);
        if (!bodyReadOk)
        {
            return readErrorResult!;
        }

        if (string.IsNullOrWhiteSpace(rawBody))
        {
            return BadRequestFailure(ErrorCodes.CommonInvalidRequest, "Request body is required.");
        }

        if (!Request.HasJsonContentType())
        {
            return BadRequestFailure(ErrorCodes.CommonInvalidRequest, "Request body must be JSON.");
        }

        CreatePiggyBankTransactionRequest? parsedRequest;
        try
        {
            parsedRequest = JsonSerializer.Deserialize<CreatePiggyBankTransactionRequest>(rawBody, JsonOptions);
        }
        catch (JsonException ex)
        {
            var isAmountParseError = ex.Path is not null
                && ex.Path.Contains("amount", StringComparison.OrdinalIgnoreCase);

            return BadRequestFailure(
                isAmountParseError ? ErrorCodes.PiggyAmountInvalid : ErrorCodes.CommonInvalidRequest,
                isAmountParseError
                    ? "Amount must be a valid positive decimal."
                    : "Request body is invalid JSON.",
                isAmountParseError ? "amount" : null);
        }

        if (parsedRequest is null)
        {
            return BadRequestFailure(ErrorCodes.CommonInvalidRequest, "Request body cannot be null.");
        }

        var result = await _piggyBankService.CreateTransactionAsync(
            userId,
            id,
            idempotencyKeyHeader,
            parsedRequest,
            rawBody,
            cancellationToken);

        if (!result.IsSuccess || result.Value is null)
        {
            var error = result.Error ?? new ApplicationError(ErrorCodes.CommonUnexpectedError, "Unexpected error.");
            return StatusCode(
                MapStatusCode(result.Status),
                ApiResponse<PiggyBankTransactionResultResponse>.Failure(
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

        return StatusCode(
            StatusCodes.Status201Created,
            ApiResponse<PiggyBankTransactionResultResponse>.Success(result.Value.Result));
    }

    private ActionResult<ApiResponse<PiggyBankTransactionResultResponse>> BadRequestFailure(
        string code,
        string message,
        string? field = null)
    {
        return StatusCode(
            StatusCodes.Status400BadRequest,
            ApiResponse<PiggyBankTransactionResultResponse>.Failure(
                message,
                [new ApiError(code, message, field)]));
    }

    private static async Task<(bool Ok, string RawBody, ActionResult<ApiResponse<PiggyBankTransactionResultResponse>>? Error)> ReadBodyLimitedAsync(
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
            if (total > MaxTransactionBodyBytes)
            {
                var errorResult = new ObjectResult(
                    ApiResponse<PiggyBankTransactionResultResponse>.Failure(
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
