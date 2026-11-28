using System.Text;
using System.Text.Json;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.DatePlans;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.DatePlans;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthPolicies.CanManageOwnDatePlans)]
[Route("api/date-plans")]
public sealed class DatePlansController : ApiControllerBase
{
    private const int MaxOptionalBodyBytes = 16 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly ICurrentUserService _currentUserService;
    private readonly IDatePlanService _datePlanService;

    public DatePlansController(
        ICurrentUserService currentUserService,
        IDatePlanService datePlanService)
    {
        _currentUserService = currentUserService;
        _datePlanService = datePlanService;
    }

    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<DatePlanSummaryResponse>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<DatePlanSummaryResponse>>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<DatePlanSummaryResponse>>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<DatePlanSummaryResponse>>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<DatePlanSummaryResponse>>), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApiResponse<PagedResult<DatePlanSummaryResponse>>>> List(
        [FromQuery] DatePlanQuery query,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<PagedResult<DatePlanSummaryResponse>>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _datePlanService.ListAsync(userId, query, cancellationToken));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDetailResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDetailResponse>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDetailResponse>), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApiResponse<DatePlanDetailResponse>>> GetById(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<DatePlanDetailResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _datePlanService.GetByIdAsync(userId, id, cancellationToken));
    }

    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDetailResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDetailResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDetailResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDetailResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDetailResponse>), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDetailResponse>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDetailResponse>), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApiResponse<DatePlanDetailResponse>>> Create(
        [FromBody] CreateDatePlanRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<DatePlanDetailResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _datePlanService.CreateAsync(userId, request, cancellationToken));
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDetailResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDetailResponse>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDetailResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDetailResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDetailResponse>), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDetailResponse>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<DatePlanDetailResponse>>> Update(
        Guid id,
        [FromBody] UpdateDatePlanRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<DatePlanDetailResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _datePlanService.UpdateAsync(userId, id, request, cancellationToken));
    }

    [HttpPost("{id:guid}/status")]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDetailResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDetailResponse>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDetailResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDetailResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDetailResponse>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<DatePlanDetailResponse>>> TransitionStatus(
        Guid id,
        [FromBody] TransitionDatePlanStatusRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<DatePlanDetailResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _datePlanService.TransitionStatusAsync(userId, id, request, cancellationToken));
    }

    [HttpPost("{id:guid}/activities")]
    [ProducesResponseType(typeof(ApiResponse<DatePlanActivityResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanActivityResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanActivityResponse>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanActivityResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanActivityResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanActivityResponse>), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanActivityResponse>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<DatePlanActivityResponse>>> AddActivity(
        Guid id,
        [FromBody] CreateDatePlanActivityRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<DatePlanActivityResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _datePlanService.AddActivityAsync(userId, id, request, cancellationToken));
    }

    [HttpPut("{id:guid}/activities/{activityId:guid}")]
    [ProducesResponseType(typeof(ApiResponse<DatePlanActivityResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanActivityResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanActivityResponse>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanActivityResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanActivityResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanActivityResponse>), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanActivityResponse>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<DatePlanActivityResponse>>> UpdateActivity(
        Guid id,
        Guid activityId,
        [FromBody] UpdateDatePlanActivityRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<DatePlanActivityResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _datePlanService.UpdateActivityAsync(userId, id, activityId, request, cancellationToken));
    }

    [HttpDelete("{id:guid}/activities/{activityId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> DeleteActivity(
        Guid id,
        Guid activityId,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedObjectFailure();
        }

        return ToNoContentResult(await _datePlanService.DeleteActivityAsync(userId, id, activityId, cancellationToken));
    }

    [HttpPost("{id:guid}/checklist-items")]
    [ProducesResponseType(typeof(ApiResponse<DatePlanChecklistItemResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanChecklistItemResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanChecklistItemResponse>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanChecklistItemResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanChecklistItemResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanChecklistItemResponse>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<DatePlanChecklistItemResponse>>> AddChecklistItem(
        Guid id,
        [FromBody] CreateDatePlanChecklistItemRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<DatePlanChecklistItemResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _datePlanService.AddChecklistItemAsync(userId, id, request, cancellationToken));
    }

    [HttpPut("{id:guid}/checklist-items/{itemId:guid}")]
    [ProducesResponseType(typeof(ApiResponse<DatePlanChecklistItemResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanChecklistItemResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanChecklistItemResponse>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanChecklistItemResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanChecklistItemResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanChecklistItemResponse>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<DatePlanChecklistItemResponse>>> UpdateChecklistItem(
        Guid id,
        Guid itemId,
        [FromBody] UpdateDatePlanChecklistItemRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<DatePlanChecklistItemResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _datePlanService.UpdateChecklistItemAsync(userId, id, itemId, request, cancellationToken));
    }

    [HttpDelete("{id:guid}/checklist-items/{itemId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> DeleteChecklistItem(
        Guid id,
        Guid itemId,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedObjectFailure();
        }

        return ToNoContentResult(await _datePlanService.DeleteChecklistItemAsync(userId, id, itemId, cancellationToken));
    }

    [HttpPost("{id:guid}/checklist-items/{itemId:guid}/complete")]
    [ProducesResponseType(typeof(ApiResponse<DatePlanChecklistItemResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanChecklistItemResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanChecklistItemResponse>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanChecklistItemResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanChecklistItemResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanChecklistItemResponse>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<DatePlanChecklistItemResponse>>> CompleteChecklistItem(
        Guid id,
        Guid itemId,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<DatePlanChecklistItemResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        CompleteDatePlanChecklistItemRequest? completeRequest = null;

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
            var (bodyReadOk, rawBody, readError) = await ReadBodyLimitedAsync(Request.Body, cancellationToken);
            if (!bodyReadOk)
            {
                return readError!;
            }

            if (!string.IsNullOrWhiteSpace(rawBody))
            {
                if (!Request.HasJsonContentType())
                {
                    return StatusCode(
                        StatusCodes.Status400BadRequest,
                        ApiResponse<DatePlanChecklistItemResponse>.Failure(
                            "Invalid request content type.",
                            [new ApiError(ErrorCodes.CommonInvalidRequest, "Request body must be JSON when provided.")]));
                }

                try
                {
                    completeRequest = JsonSerializer.Deserialize<CompleteDatePlanChecklistItemRequest>(rawBody, JsonOptions);
                }
                catch (JsonException)
                {
                    return StatusCode(
                        StatusCodes.Status400BadRequest,
                        ApiResponse<DatePlanChecklistItemResponse>.Failure(
                            "Invalid request body.",
                            [new ApiError(ErrorCodes.CommonInvalidRequest, "Request body is invalid JSON.")]));
                }
            }
        }

        return ToActionResult(await _datePlanService.CompleteChecklistItemAsync(userId, id, itemId, completeRequest, cancellationToken));
    }

    [HttpGet("{id:guid}/diary-notes")]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<DatePlanDiaryNoteResponse>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<DatePlanDiaryNoteResponse>>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<DatePlanDiaryNoteResponse>>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<IReadOnlyList<DatePlanDiaryNoteResponse>>), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<DatePlanDiaryNoteResponse>>>> ListDiaryNotes(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<IReadOnlyList<DatePlanDiaryNoteResponse>>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _datePlanService.ListDiaryNotesAsync(userId, id, cancellationToken));
    }

    [HttpGet("{id:guid}/diary-notes/{noteId:guid}")]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDiaryNoteResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDiaryNoteResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDiaryNoteResponse>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDiaryNoteResponse>), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApiResponse<DatePlanDiaryNoteResponse>>> GetDiaryNoteById(
        Guid id,
        Guid noteId,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<DatePlanDiaryNoteResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _datePlanService.GetDiaryNoteByIdAsync(userId, id, noteId, cancellationToken));
    }

    [HttpPost("{id:guid}/diary-notes")]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDiaryNoteResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDiaryNoteResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDiaryNoteResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDiaryNoteResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDiaryNoteResponse>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDiaryNoteResponse>), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApiResponse<DatePlanDiaryNoteResponse>>> CreateDiaryNote(
        Guid id,
        [FromBody] CreateDatePlanDiaryNoteRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<DatePlanDiaryNoteResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _datePlanService.CreateDiaryNoteAsync(userId, id, request, cancellationToken));
    }

    [HttpPut("{id:guid}/diary-notes/{noteId:guid}")]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDiaryNoteResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDiaryNoteResponse>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDiaryNoteResponse>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDiaryNoteResponse>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDiaryNoteResponse>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<DatePlanDiaryNoteResponse>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<DatePlanDiaryNoteResponse>>> UpdateDiaryNote(
        Guid id,
        Guid noteId,
        [FromBody] UpdateDatePlanDiaryNoteRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<DatePlanDiaryNoteResponse>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        return ToActionResult(await _datePlanService.UpdateDiaryNoteAsync(userId, id, noteId, request, cancellationToken));
    }

    [HttpDelete("{id:guid}/diary-notes/{noteId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> DeleteDiaryNote(
        Guid id,
        Guid noteId,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedObjectFailure();
        }

        return ToNoContentResult(await _datePlanService.DeleteDiaryNoteAsync(userId, id, noteId, cancellationToken));
    }

    private UnauthorizedObjectResult UnauthorizedObjectFailure()
    {
        return Unauthorized(ApiResponse<object>.Failure(
            "Access token is invalid.",
            [new ApiError(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.")]));
    }

    private static async Task<(bool Ok, string RawBody, ActionResult<ApiResponse<DatePlanChecklistItemResponse>>? Error)> ReadBodyLimitedAsync(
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
            if (total > MaxOptionalBodyBytes)
            {
                var errorResult = new ObjectResult(
                    ApiResponse<DatePlanChecklistItemResponse>.Failure(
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
