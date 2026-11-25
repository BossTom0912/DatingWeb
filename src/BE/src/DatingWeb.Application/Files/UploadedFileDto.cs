namespace DatingWeb.Application.Files;

public sealed record UploadedFileDto(
    Guid Id,
    string OriginalFileName,
    string ContentType,
    long FileSizeBytes,
    DateTime CreatedAt);
