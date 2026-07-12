using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class UploadedFile : Entity
{
    public Guid? OwnerUserId { get; private set; }
    public string OriginalFileName { get; private set; } = string.Empty;
    public string StoredFileName { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public long FileSizeBytes { get; private set; }
    public string StorageProvider { get; private set; } = string.Empty;
    public string StoragePath { get; private set; } = string.Empty;
    public string? PublicUrl { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public bool IsDeleted { get; private set; }
}
