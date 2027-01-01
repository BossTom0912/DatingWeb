namespace DatingWeb.Application.Common;

public interface IDbExceptionMapper
{
    ApplicationError Map(Exception exception);
    ApplicationError Map(Exception exception, string? concurrencyErrorCode);
    ApplicationResultStatus GetStatusCode(Exception exception);
}
