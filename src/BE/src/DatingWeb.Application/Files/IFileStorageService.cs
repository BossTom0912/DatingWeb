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

    /// <summary>
    /// Side-effect-free check verifying file existence, uploader ownership, purpose, couple provenance,
    /// non-attachment, and backing content existence. Does not mutate tracked state or call SaveChangesAsync.
    /// </summary>
    Task ValidateFileOwnershipAndPurposeAsync(
        Guid fileId, 
        FilePurpose expectedPurpose, 
        Guid expectedOwnerUserId, 
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Side-effect-free batch check verifying multiple files in O(1) DB roundtrips.
    /// </summary>
    Task ValidateFilesOwnershipAndPurposeAsync(
        IReadOnlyList<Guid> fileIds,
        FilePurpose expectedPurpose,
        Guid expectedOwnerUserId,
        CancellationToken cancellationToken = default)
    {
        return ValidateFilesOwnershipAndPurposeFallbackAsync(
            fileIds,
            expectedPurpose,
            expectedOwnerUserId,
            cancellationToken);
    }

    private async Task ValidateFilesOwnershipAndPurposeFallbackAsync(
        IReadOnlyList<Guid> fileIds,
        FilePurpose expectedPurpose,
        Guid expectedOwnerUserId,
        CancellationToken cancellationToken)
    {
        foreach (var fileId in fileIds)
        {
            await ValidateFileOwnershipAndPurposeAsync(
                fileId,
                expectedPurpose,
                expectedOwnerUserId,
                cancellationToken);
        }
    }
}
