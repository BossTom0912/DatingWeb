namespace DatingWeb.Application.Common;

public enum ApplicationResultStatus
{
    Ok,
    Created,
    ValidationError,
    Unauthorized,
    Forbidden,
    NotFound,
    Conflict,
    ServiceUnavailable,
    InternalServerError,
    NoContent,
    UnprocessableEntity
}
