using System.Security.Cryptography;
using DatingWeb.Application.Common;
using DatingWeb.Application.Files;

namespace DatingWeb.Infrastructure.Files;

public enum DetectedImageFormat
{
    Unknown = 0,
    Jpeg = 1,
    Png = 2,
    Webp = 3
}

public sealed class ValidatedUploadPayload : IDisposable, IAsyncDisposable
{
    public ValidatedUploadPayload(
        string safeOriginalFileName,
        string normalizedExtension,
        string normalizedContentType,
        long sizeBytes,
        string sha256Hash,
        FileStream content,
        string tempFilePath)
    {
        SafeOriginalFileName = safeOriginalFileName;
        NormalizedExtension = normalizedExtension;
        NormalizedContentType = normalizedContentType;
        SizeBytes = sizeBytes;
        Sha256Hash = sha256Hash;
        Content = content;
        TempFilePath = tempFilePath;
    }

    public string SafeOriginalFileName { get; }
    public string NormalizedExtension { get; }
    public string NormalizedContentType { get; }
    public long SizeBytes { get; }
    public string Sha256Hash { get; }
    public FileStream Content { get; }
    public string TempFilePath { get; }

    public void Dispose()
    {
        Content.Dispose();
        FileValidationHelper.TryDeleteTempFile(TempFilePath);
    }

    public async ValueTask DisposeAsync()
    {
        await Content.DisposeAsync();
        FileValidationHelper.TryDeleteTempFile(TempFilePath);
    }
}

public static class FileValidationHelper
{
    public static bool TryParsePurpose(string? rawPurpose, out FilePurpose purpose)
    {
        purpose = default;
        if (string.IsNullOrWhiteSpace(rawPurpose))
        {
            return false;
        }

        var trimmed = rawPurpose.Trim();
        if (string.Equals(trimmed, nameof(FilePurpose.Avatar), StringComparison.OrdinalIgnoreCase))
        {
            purpose = FilePurpose.Avatar;
            return true;
        }

        if (string.Equals(trimmed, nameof(FilePurpose.MemoryImage), StringComparison.OrdinalIgnoreCase))
        {
            purpose = FilePurpose.MemoryImage;
            return true;
        }

        if (string.Equals(trimmed, nameof(FilePurpose.DatePlanCover), StringComparison.OrdinalIgnoreCase))
        {
            purpose = FilePurpose.DatePlanCover;
            return true;
        }

        if (string.Equals(trimmed, nameof(FilePurpose.CoupleHeroBackground), StringComparison.OrdinalIgnoreCase))
        {
            purpose = FilePurpose.CoupleHeroBackground;
            return true;
        }

        if (string.Equals(trimmed, nameof(FilePurpose.SupportAttachment), StringComparison.OrdinalIgnoreCase))
        {
            purpose = FilePurpose.SupportAttachment;
            return true;
        }

        return false;
    }

    public static async Task<ValidatedUploadPayload> ValidateAndStageToTempFileAsync(
        Stream? contentStream,
        string? originalFileName,
        string? contentType,
        FilePurpose purpose,
        FileStorageOptions options,
        CancellationToken cancellationToken,
        long? maxBytesOverride = null,
        string? tempDirectory = null)
    {
        if (contentStream is null || string.IsNullOrWhiteSpace(originalFileName))
        {
            throw new FileOperationException(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.FileEmpty,
                "Uploaded file is required.",
                "file");
        }

        var safeFileName = ValidateFileNameAndGetSafeName(originalFileName, options, out var normalizedExtension);
        var normalizedMime = ValidateMimeType(contentType, normalizedExtension, options);

        var maxBytes = maxBytesOverride ?? options.GetMaxSizeBytes(purpose);
        if (contentStream.CanSeek)
        {
            if (contentStream.Length == 0)
            {
                throw new FileOperationException(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.FileEmpty,
                    "Uploaded file cannot be empty.",
                    "file");
            }

            if (contentStream.Length > maxBytes)
            {
                throw new FileOperationException(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.FileTooLarge,
                    $"File exceeds maximum allowed size of {maxBytes} bytes for {purpose}.",
                    "file");
            }
        }

        var effectiveTempDir = string.IsNullOrWhiteSpace(tempDirectory)
            ? Path.GetTempPath()
            : tempDirectory;
        Directory.CreateDirectory(effectiveTempDir);
        var tempFilePath = Path.Combine(effectiveTempDir, $"dw_upload_{Guid.NewGuid():N}.tmp");

        FileStream? tempStream = null;
        var ownershipTransferred = false;
        try
        {
            tempStream = new FileStream(
                tempFilePath,
                FileMode.CreateNew,
                FileAccess.ReadWrite,
                FileShare.None,
                bufferSize: 81920,
                useAsync: true);

            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var chunk = new byte[81920];
            var headerBuffer = new byte[32];
            var headerLength = 0;
            long totalBytes = 0;

            int bytesRead;
            while ((bytesRead = await contentStream.ReadAsync(chunk, cancellationToken)) > 0)
            {
                totalBytes += bytesRead;
                if (totalBytes > maxBytes)
                {
                    throw new FileOperationException(
                        ApplicationResultStatus.ValidationError,
                        ErrorCodes.FileTooLarge,
                        $"File exceeds maximum allowed size of {maxBytes} bytes for {purpose}.",
                        "file");
                }

                if (headerLength < headerBuffer.Length)
                {
                    var copyCount = Math.Min(bytesRead, headerBuffer.Length - headerLength);
                    Buffer.BlockCopy(chunk, 0, headerBuffer, headerLength, copyCount);
                    headerLength += copyCount;
                }

                hasher.AppendData(chunk, 0, bytesRead);
                await tempStream.WriteAsync(chunk.AsMemory(0, bytesRead), cancellationToken);
            }

            if (totalBytes == 0)
            {
                throw new FileOperationException(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.FileEmpty,
                    "Uploaded file cannot be empty.",
                    "file");
            }

            if (!HasMatchingImageSignature(headerBuffer, headerLength, normalizedExtension, normalizedMime))
            {
                throw new FileOperationException(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.FileMimeNotAllowed,
                    "File content signature does not match an allowed image format or declared MIME type.",
                    "file");
            }

            var hashBytes = hasher.GetHashAndReset();
            var sha256Hex = Convert.ToHexString(hashBytes).ToLowerInvariant();
            await tempStream.FlushAsync(cancellationToken);
            tempStream.Position = 0;

            ownershipTransferred = true;
            return new ValidatedUploadPayload(
                safeFileName,
                normalizedExtension,
                normalizedMime,
                totalBytes,
                sha256Hex,
                tempStream,
                tempFilePath);
        }
        finally
        {
            if (!ownershipTransferred)
            {
                if (tempStream is not null)
                {
                    await tempStream.DisposeAsync();
                }

                TryDeleteTempFile(tempFilePath);
            }
        }
    }

    internal static void TryDeleteTempFile(string path)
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
            // Best-effort temp cleanup
        }
    }

    private static string ValidateFileNameAndGetSafeName(
        string rawFileName,
        FileStorageOptions options,
        out string normalizedExtension)
    {
        if (rawFileName.IndexOf('\0') >= 0
            || rawFileName.Any(char.IsControl)
            || rawFileName.Contains('/')
            || rawFileName.Contains('\\')
            || rawFileName.Contains(':')
            || rawFileName.Contains("..", StringComparison.Ordinal))
        {
            throw new FileOperationException(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.FileInvalidFormat,
                "File name contains invalid path or control characters.",
                "file");
        }

        var trimmed = rawFileName.Trim();
        if (trimmed.Length == 0)
        {
            throw new FileOperationException(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.FileEmpty,
                "Uploaded file name is required.",
                "file");
        }

        if (trimmed.Length > 255)
        {
            throw new FileOperationException(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationMaxLength,
                "File name cannot exceed 255 characters.",
                "file");
        }

        if (trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || !string.Equals(Path.GetFileName(trimmed), trimmed, StringComparison.Ordinal))
        {
            throw new FileOperationException(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.FileInvalidFormat,
                "File name is invalid.",
                "file");
        }

        var dotCount = trimmed.Count(c => c == '.');
        if (!options.AllowMultipleDotsInFileName && dotCount != 1)
        {
            throw new FileOperationException(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.FileExtensionNotAllowed,
                "File must have a single valid image extension.",
                "file");
        }

        var stem = Path.GetFileNameWithoutExtension(trimmed);
        var ext = Path.GetExtension(trimmed).ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(stem) || string.IsNullOrWhiteSpace(ext))
        {
            throw new FileOperationException(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.FileExtensionNotAllowed,
                "File extension is missing or invalid.",
                "file");
        }

        var allowedExts = options.AllowedExtensions
            .Select(e => e.Trim().StartsWith('.') ? e.Trim().ToLowerInvariant() : "." + e.Trim().ToLowerInvariant())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (!allowedExts.Contains(ext))
        {
            throw new FileOperationException(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.FileExtensionNotAllowed,
                $"File extension '{ext}' is not allowed.",
                "file");
        }

        normalizedExtension = ext;
        return trimmed;
    }

    private static string ValidateMimeType(
        string? rawContentType,
        string normalizedExtension,
        FileStorageOptions options)
    {
        var normalizedMime = rawContentType?
            .Split(';', 2)[0]
            .Trim()
            .ToLowerInvariant();

        if (string.IsNullOrWhiteSpace(normalizedMime))
        {
            throw new FileOperationException(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.FileMimeNotAllowed,
                "File MIME content type is required.",
                "file");
        }

        var allowedMimes = options.AllowedContentTypes
            .Select(m => m.Trim().ToLowerInvariant())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (!allowedMimes.Contains(normalizedMime))
        {
            throw new FileOperationException(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.FileMimeNotAllowed,
                $"MIME type '{normalizedMime}' is not allowed.",
                "file");
        }

        var expectedMimeForExt = normalizedExtension switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",
            _ => string.Empty
        };

        if (!string.Equals(normalizedMime, expectedMimeForExt, StringComparison.OrdinalIgnoreCase))
        {
            throw new FileOperationException(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.FileMimeNotAllowed,
                "File extension does not match the declared MIME type.",
                "file");
        }

        return normalizedMime;
    }

    private static bool HasMatchingImageSignature(byte[] buffer, int headerLength, string ext, string mime)
    {
        var detected = DetectImageFormat(buffer.AsSpan(0, headerLength));
        var expected = ExpectedFormatFromExtensionAndMime(ext, mime);
        return detected != DetectedImageFormat.Unknown && detected == expected;
    }

    private static DetectedImageFormat DetectImageFormat(ReadOnlySpan<byte> header)
    {
        // JPEG: FF D8 FF followed by valid JPEG marker (>= 0xC0)
        if (header.Length >= 4
            && header[0] == 0xFF
            && header[1] == 0xD8
            && header[2] == 0xFF
            && header[3] >= 0xC0)
        {
            return DetectedImageFormat.Jpeg;
        }

        // PNG: 89 50 4E 47 0D 0A 1A 0A
        if (header.Length >= 8
            && header[0] == 0x89
            && header[1] == 0x50
            && header[2] == 0x4E
            && header[3] == 0x47
            && header[4] == 0x0D
            && header[5] == 0x0A
            && header[6] == 0x1A
            && header[7] == 0x0A)
        {
            return DetectedImageFormat.Png;
        }

        // WebP: RIFF....WEBP
        if (header.Length >= 12
            && header[0] == (byte)'R'
            && header[1] == (byte)'I'
            && header[2] == (byte)'F'
            && header[3] == (byte)'F'
            && header[8] == (byte)'W'
            && header[9] == (byte)'E'
            && header[10] == (byte)'B'
            && header[11] == (byte)'P')
        {
            return DetectedImageFormat.Webp;
        }

        return DetectedImageFormat.Unknown;
    }

    private static DetectedImageFormat ExpectedFormatFromExtensionAndMime(string ext, string mime)
    {
        return (ext, mime) switch
        {
            (".jpg" or ".jpeg", "image/jpeg") => DetectedImageFormat.Jpeg,
            (".png", "image/png") => DetectedImageFormat.Png,
            (".webp", "image/webp") => DetectedImageFormat.Webp,
            _ => DetectedImageFormat.Unknown
        };
    }
}
