namespace DatingWeb.Application.Common;

public sealed record ApplicationError(
    string Code,
    string Message,
    string? Field = null,
    object? Details = null);
