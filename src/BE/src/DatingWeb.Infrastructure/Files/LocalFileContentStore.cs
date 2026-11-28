using DatingWeb.Application.Files;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace DatingWeb.Infrastructure.Files;

public sealed class LocalFileContentStore : IFileContentStore
{
    private readonly string _rootDirectory;
    private readonly string _rootDirectoryWithSep;
    private readonly string _stagingDirectory;

    public string ProviderName => FileStorageProviders.Local;

    public LocalFileContentStore(
        IOptions<FileStorageOptions> options,
        IHostEnvironment? hostEnvironment = null,
        IWebHostEnvironment? webHostEnvironment = null)
    {
        var value = options.Value;
        if (string.IsNullOrWhiteSpace(value.LocalRootPath))
        {
            throw new InvalidOperationException("FileStorage:LocalRootPath must be configured.");
        }

        var contentRoot = !string.IsNullOrWhiteSpace(hostEnvironment?.ContentRootPath)
            ? hostEnvironment.ContentRootPath
            : AppContext.BaseDirectory;

        var candidateRoot = Path.IsPathRooted(value.LocalRootPath)
            ? value.LocalRootPath
            : Path.Combine(contentRoot, value.LocalRootPath);

        _rootDirectory = Path.GetFullPath(candidateRoot)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        _rootDirectoryWithSep = _rootDirectory + Path.DirectorySeparatorChar;

        EnsureOutsideWebRoot(_rootDirectoryWithSep, contentRoot, webHostEnvironment?.WebRootPath);

        _stagingDirectory = Path.Combine(_rootDirectory, "_staging");
    }

    public async Task SaveAsync(
        Stream content,
        string relativeStorageKey,
        long expectedSizeBytes,
        CancellationToken cancellationToken = default)
    {
        if (expectedSizeBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(expectedSizeBytes), "Expected file size must be positive.");
        }

        var targetFullPath = ResolveSafePath(relativeStorageKey);
        var targetDirectory = Path.GetDirectoryName(targetFullPath)
            ?? throw new InvalidOperationException("Target directory cannot be resolved.");

        Directory.CreateDirectory(_stagingDirectory);
        Directory.CreateDirectory(targetDirectory);

        var stagingFilePath = Path.Combine(_stagingDirectory, $"{Guid.NewGuid():N}.tmp");

        try
        {
            long totalWritten = 0;
            await using (var stagingStream = new FileStream(
                stagingFilePath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                useAsync: true))
            {
                var buffer = new byte[81920];
                int bytesRead;
                while ((bytesRead = await content.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    await stagingStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
                    totalWritten += bytesRead;
                }

                await stagingStream.FlushAsync(cancellationToken);
            }

            if (totalWritten != expectedSizeBytes
                || !File.Exists(stagingFilePath)
                || new FileInfo(stagingFilePath).Length != expectedSizeBytes)
            {
                throw new IOException("Staged file verification failed after writing to local storage.");
            }

            File.Move(stagingFilePath, targetFullPath, overwrite: false);

            if (!File.Exists(targetFullPath) || new FileInfo(targetFullPath).Length != expectedSizeBytes)
            {
                throw new IOException("Final stored file verification failed after move.");
            }
        }
        catch
        {
            TryDeleteFile(stagingFilePath);
            TryDeleteFile(targetFullPath);
            throw;
        }
        finally
        {
            TryDeleteFile(stagingFilePath);
        }
    }

    public Task<Stream?> OpenReadAsync(string relativeStorageKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var targetFullPath = ResolveSafePath(relativeStorageKey);
        if (!File.Exists(targetFullPath))
        {
            return Task.FromResult<Stream?>(null);
        }

        Stream stream = new FileStream(
            targetFullPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 81920,
            useAsync: true);

        return Task.FromResult<Stream?>(stream);
    }

    public Task<bool> ExistsAsync(string relativeStorageKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var targetFullPath = ResolveSafePath(relativeStorageKey);
        return Task.FromResult(File.Exists(targetFullPath));
    }

    public Task DeleteIfExistsAsync(string relativeStorageKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var targetFullPath = ResolveSafePath(relativeStorageKey);
        TryDeleteFile(targetFullPath);
        return Task.CompletedTask;
    }

    private string ResolveSafePath(string relativeStorageKey)
    {
        if (string.IsNullOrWhiteSpace(relativeStorageKey))
        {
            throw new ArgumentException("Storage key cannot be empty.", nameof(relativeStorageKey));
        }

        if (Path.IsPathRooted(relativeStorageKey)
            || relativeStorageKey.Contains("..", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Storage key contains invalid path segments.");
        }

        var normalizedRelative = relativeStorageKey
            .Replace('/', Path.DirectorySeparatorChar)
            .Replace('\\', Path.DirectorySeparatorChar)
            .TrimStart(Path.DirectorySeparatorChar);

        var combined = Path.GetFullPath(Path.Combine(_rootDirectory, normalizedRelative));
        if (!combined.StartsWith(_rootDirectoryWithSep, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Resolved storage path escapes configured root directory.");
        }

        return combined;
    }

    private static void EnsureOutsideWebRoot(string rootWithSep, string contentRoot, string? webRootPath)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(webRootPath))
        {
            candidates.Add(webRootPath);
        }

        candidates.Add(Path.Combine(contentRoot, "wwwroot"));

        foreach (var candidate in candidates)
        {
            var normalizedWebRoot = Path.GetFullPath(candidate)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

            if (rootWithSep.StartsWith(normalizedWebRoot, StringComparison.OrdinalIgnoreCase)
                || string.Equals(rootWithSep, normalizedWebRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("FileStorage:LocalRootPath must reside outside the public webroot.");
            }
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup
        }
    }
}
