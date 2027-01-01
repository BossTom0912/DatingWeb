using DatingWeb.Api.Options;
using DatingWeb.Application.Auth;
using DatingWeb.Application.Common;
using DatingWeb.Application.Files;
using DatingWeb.Contracts.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace DatingWeb.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/files")]
public sealed class FilesController : ApiControllerBase
{
    private static readonly IReadOnlyDictionary<FilePurpose, string[]> PurposePolicies =
        new Dictionary<FilePurpose, string[]>
        {
            [FilePurpose.Avatar] = [AuthPolicies.CanManageOwnProfile],
            [FilePurpose.MemoryImage] = [AuthPolicies.CanManageOwnMemories],
            [FilePurpose.DatePlanCover] = [AuthPolicies.CanManageOwnDatePlans],
            [FilePurpose.CoupleHeroBackground] = [AuthPolicies.CanManageOwnCouple],
            [FilePurpose.SupportAttachment] = [AuthPolicies.CanCreateSupportTicket, AuthPolicies.CanManageSupportTickets]
        };

    private readonly ICurrentUserService _currentUserService;
    private readonly IFileApplicationService _fileApplicationService;
    private readonly IAuthorizationService? _authorizationService;

    public FilesController(
        ICurrentUserService currentUserService,
        IFileApplicationService fileApplicationService,
        IAuthorizationService? authorizationService = null)
    {
        _currentUserService = currentUserService;
        _fileApplicationService = fileApplicationService;
        _authorizationService = authorizationService;
    }

    [EnableRateLimiting(RateLimitingPolicies.FileUpload)]
    [HttpPost]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(ApiResponse<UploadedFileDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<UploadedFileDto>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<UploadedFileDto>), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiResponse<UploadedFileDto>), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ApiResponse<UploadedFileDto>), StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<ApiResponse<UploadedFileDto>>> Upload(
        [FromForm] UploadFileRequest request,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            return UnauthorizedFailure<UploadedFileDto>(
                ErrorCodes.AuthAccessTokenInvalid,
                "Access token is invalid.");
        }

        if (string.IsNullOrWhiteSpace(request.Purpose))
        {
            return ToActionResult(ApplicationResult<UploadedFileDto>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "File purpose is required.",
                "purpose"));
        }

        if (!TryParsePurpose(request.Purpose, out var parsedPurpose))
        {
            return ToActionResult(ApplicationResult<UploadedFileDto>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "Purpose must be Avatar, MemoryImage, DatePlanCover, CoupleHeroBackground, or SupportAttachment.",
                "purpose"));
        }

        if (!await IsAuthorizedForPurposeAsync(parsedPurpose))
        {
            const string message = "You do not have permission to upload files for this purpose.";
            return StatusCode(
                StatusCodes.Status403Forbidden,
                ApiResponse<UploadedFileDto>.Failure(
                    message,
                    [new ApiError(ErrorCodes.AuthPermissionRequired, message)]));
        }

        var file = request.File;
        await using var contentStream = file?.OpenReadStream();
        var result = await _fileApplicationService.UploadAsync(
            contentStream,
            file?.FileName,
            file?.ContentType,
            request.Purpose,
            userId,
            cancellationToken);

        return ToActionResult(result);
    }

    private async Task<bool> IsAuthorizedForPurposeAsync(FilePurpose purpose)
    {
        if (!PurposePolicies.TryGetValue(purpose, out var requiredPolicies) || requiredPolicies.Length == 0)
        {
            return false;
        }

        if (_authorizationService is not null && User is not null)
        {
            foreach (var policy in requiredPolicies)
            {
                var authResult = await _authorizationService.AuthorizeAsync(User, policy);
                if (authResult.Succeeded)
                {
                    return true;
                }
            }

            return false;
        }

        return requiredPolicies.Any(policy =>
            _currentUserService.Permissions.Contains(policy, StringComparer.Ordinal));
    }

    private static bool TryParsePurpose(string rawPurpose, out FilePurpose purpose)
    {
        purpose = default;
        var trimmed = rawPurpose.Trim();
        if (string.Equals(trimmed, nameof(FilePurpose.Avatar), StringComparison.OrdinalIgnoreCase))
        {
            purpose = FilePurpose.Avatar;
            return true;
        }

        if (string.Equals(trimmed, nameof(FilePurpose.MemoryImage), StringComparison.OrdinalIgnoreCase))
        {
            purpose = FilePurpose.MemoryImage;
            return true;
        }

        if (string.Equals(trimmed, nameof(FilePurpose.DatePlanCover), StringComparison.OrdinalIgnoreCase))
        {
            purpose = FilePurpose.DatePlanCover;
            return true;
        }

        if (string.Equals(trimmed, nameof(FilePurpose.CoupleHeroBackground), StringComparison.OrdinalIgnoreCase))
        {
            purpose = FilePurpose.CoupleHeroBackground;
            return true;
        }

        if (string.Equals(trimmed, nameof(FilePurpose.SupportAttachment), StringComparison.OrdinalIgnoreCase))
        {
            purpose = FilePurpose.SupportAttachment;
            return true;
        }

        return false;
    }

    [HttpGet("{id:guid}/content")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetContent(Guid id, CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
        {
            var unauthorized = ApiResponse<object>.Failure(
                "Access token is invalid.",
                [new ApiError(ErrorCodes.AuthAccessTokenInvalid, "Access token is invalid.")]);
            return Unauthorized(unauthorized);
        }

        var result = await _fileApplicationService.GetContentAsync(id, userId, cancellationToken);
        if (!result.IsSuccess || result.Value is null)
        {
            var error = result.Error ?? new ApplicationError(ErrorCodes.FileNotFound, "File was not found.");
            return StatusCode(
                MapStatusCode(result.Status),
                ApiResponse<object>.Failure(error.Message, [new ApiError(error.Code, error.Message, error.Field, error.Details)]));
        }

        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, no-store";

        return File(result.Value.Stream, result.Value.ContentType);
    }

    /// <summary>
    /// Multipart form payload for file uploads; wrapped in a class so Swashbuckle can generate the schema without throwing on [FromForm] alongside IFormFile.
    /// </summary>
    public sealed class UploadFileRequest
    {
        public IFormFile? File { get; set; }

        public string? Purpose { get; set; }
    }
}
