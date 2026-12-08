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
    private readonly ICurrentUserService _currentUserService;
    private readonly IFileApplicationService _fileApplicationService;

    public FilesController(
        ICurrentUserService currentUserService,
        IFileApplicationService fileApplicationService)
    {
        _currentUserService = currentUserService;
        _fileApplicationService = fileApplicationService;
    }

    [EnableRateLimiting(RateLimitingPolicies.FileUpload)]
    [HttpPost]
    [Consumes("multipart/form-data")]
    [ProducesResponseType(typeof(ApiResponse<UploadedFileDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<UploadedFileDto>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse<UploadedFileDto>), StatusCodes.Status401Unauthorized)]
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
