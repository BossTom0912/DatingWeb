using System.Text.Json.Serialization;

namespace DatingWeb.Contracts.Common;

public sealed record ApiResponse<T>(
    [property: JsonPropertyName("success")]
    bool IsSuccess,
    string? Message,
    T? Data,
    IReadOnlyCollection<ApiError> Errors)
{
    public static ApiResponse<T> Success(T data, string? message = null)
    {
        return new ApiResponse<T>(true, message ?? "OK", data, Array.Empty<ApiError>());
    }

    public static ApiResponse<T> Failure(string message, IReadOnlyCollection<ApiError>? errors = null)
    {
        return new ApiResponse<T>(false, message, default, errors ?? Array.Empty<ApiError>());
    }
}
