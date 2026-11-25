namespace DatingWeb.Application.Files;

public interface IFileStorageService
{
    Task<UploadedFileDto> UploadAsync(
        Stream contentStream, 
        string originalFileName, 
        string contentType, 
        FilePurpose purpose, 
        Guid ownerUserId, 
        CancellationToken cancellationToken = default);

    Task<FileDownloadResult?> GetContentAsync(
        Guid fileId, 
        Guid currentUserId, 
        CancellationToken cancellationToken = default);

    Task ValidateFileOwnershipAndPurposeAsync(
        Guid fileId, 
        FilePurpose expectedPurpose, 
        Guid expectedOwnerUserId, 
        CancellationToken cancellationToken = default);
}
