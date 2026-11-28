using DatingWeb.Application.Common;

namespace DatingWeb.Application.Files;

public sealed class FileOperationException : Exception
{
    public ApplicationResultStatus Status { get; }
    public string ErrorCode { get; }
    public string? Field { get; }

    public FileOperationException(
        ApplicationResultStatus status,
        string errorCode,
        string message,
        string? field = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Status = status;
        ErrorCode = errorCode;
        Field = field;
    }

    public ApplicationResult<T> ToFailure<T>()
    {
        return ApplicationResult<T>.Failure(Status, ErrorCode, Message, Field);
    }
}
