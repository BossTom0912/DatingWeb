using DatingWeb.Application.Common;

namespace DatingWeb.Application.Files;

public interface IFileApplicationService
{
    Task<ApplicationResult<UploadedFileDto>> UploadAsync(
        Stream? contentStream,
        string? originalFileName,
        string? contentType,
        string? purpose,
        Guid ownerUserId,
        CancellationToken cancellationToken = default);

    Task<ApplicationResult<FileDownloadResult>> GetContentAsync(
        Guid fileId,
        Guid currentUserId,
        CancellationToken cancellationToken = default);
}
