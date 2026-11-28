namespace DatingWeb.Application.Files;

public interface IFileContentStore
{
    string ProviderName { get; }

    Task SaveAsync(
        Stream content,
        string relativeStorageKey,
        long expectedSizeBytes,
        CancellationToken cancellationToken = default);

    Task<Stream?> OpenReadAsync(
        string relativeStorageKey,
        CancellationToken cancellationToken = default);

    Task<bool> ExistsAsync(
        string relativeStorageKey,
        CancellationToken cancellationToken = default);

    Task DeleteIfExistsAsync(
        string relativeStorageKey,
        CancellationToken cancellationToken = default);
}
