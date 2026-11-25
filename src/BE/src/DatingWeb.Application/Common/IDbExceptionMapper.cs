namespace DatingWeb.Application.Common;

public interface IDbExceptionMapper
{
    ApplicationError Map(Exception exception);
    ApplicationResultStatus GetStatusCode(Exception exception);
}
