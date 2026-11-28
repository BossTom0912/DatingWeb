using DatingWeb.Application.Common;
using DatingWeb.Contracts.Common;
using Microsoft.AspNetCore.Mvc;

namespace DatingWeb.Api.Controllers;

public abstract class ApiControllerBase : ControllerBase
{
    protected ActionResult<ApiResponse<T>> ToActionResult<T>(ApplicationResult<T> result)
    {
        if (result.IsSuccess)
        {
            if (result.Status == ApplicationResultStatus.NoContent)
            {
                return NoContent();
            }

            if (result.Value is not null)
            {
                var response = ApiResponse<T>.Success(result.Value);
                return result.Status == ApplicationResultStatus.Created
                    ? StatusCode(StatusCodes.Status201Created, response)
                    : Ok(response);
            }
        }

        var error = result.Error ?? new ApplicationError(
            ErrorCodes.CommonUnexpectedError,
            "Unexpected error.");

        var failure = ApiResponse<T>.Failure(
            error.Message,
            [new ApiError(error.Code, error.Message, error.Field, error.Details)]);

        return StatusCode(MapStatusCode(result.Status), failure);
    }

    protected IActionResult ToNoContentResult(ApplicationResult<bool> result)
    {
        if (result.IsSuccess)
        {
            return NoContent();
        }

        var error = result.Error ?? new ApplicationError(
            ErrorCodes.CommonUnexpectedError,
            "Unexpected error.");

        var failure = ApiResponse<object>.Failure(
            error.Message,
            [new ApiError(error.Code, error.Message, error.Field, error.Details)]);

        return StatusCode(MapStatusCode(result.Status), failure);
    }

    protected ActionResult<ApiResponse<T>> UnauthorizedFailure<T>(string code, string message)
    {
        var failure = ApiResponse<T>.Failure(
            message,
            [new ApiError(code, message)]);

        return Unauthorized(failure);
    }

    protected static int MapStatusCode(ApplicationResultStatus status)
    {
        return status switch
        {
            ApplicationResultStatus.Created => StatusCodes.Status201Created,
            ApplicationResultStatus.NoContent => StatusCodes.Status204NoContent,
            ApplicationResultStatus.ValidationError => StatusCodes.Status400BadRequest,
            ApplicationResultStatus.Unauthorized => StatusCodes.Status401Unauthorized,
            ApplicationResultStatus.Forbidden => StatusCodes.Status403Forbidden,
            ApplicationResultStatus.NotFound => StatusCodes.Status404NotFound,
            ApplicationResultStatus.Conflict => StatusCodes.Status409Conflict,
            ApplicationResultStatus.UnprocessableEntity => StatusCodes.Status422UnprocessableEntity,
            ApplicationResultStatus.ServiceUnavailable => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status500InternalServerError
        };
    }
}
