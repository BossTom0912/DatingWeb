namespace DatingWeb.Application.Common;

public sealed class ApplicationResult<T>
{
    private ApplicationResult(T value, ApplicationResultStatus status)
    {
        Value = value;
        Status = status;
    }

    private ApplicationResult(ApplicationError error, ApplicationResultStatus status)
    {
        Error = error;
        Status = status;
    }

    public bool IsSuccess => Error is null;
    public T? Value { get; }
    public ApplicationError? Error { get; }
    public ApplicationResultStatus Status { get; }

    public static ApplicationResult<T> Success(T value, ApplicationResultStatus status = ApplicationResultStatus.Ok)
    {
        return new ApplicationResult<T>(value, status);
    }

    public static ApplicationResult<T> Failure(
        ApplicationResultStatus status,
        string code,
        string message,
        string? field = null,
        object? details = null)
    {
        return new ApplicationResult<T>(new ApplicationError(code, message, field, details), status);
    }
}
