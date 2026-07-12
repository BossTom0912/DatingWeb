namespace DatingWeb.Contracts.Common;

public sealed record ApiResponse<T>(
    bool IsSuccess,
    string? Message,
    T? Data,
    IReadOnlyCollection<string> Errors)
{
    public static ApiResponse<T> Success(T data, string? message = null)
    {
        return new ApiResponse<T>(true, message, data, Array.Empty<string>());
    }

    public static ApiResponse<T> Failure(string message, IReadOnlyCollection<string>? errors = null)
    {
        return new ApiResponse<T>(false, message, default, errors ?? Array.Empty<string>());
    }
}
