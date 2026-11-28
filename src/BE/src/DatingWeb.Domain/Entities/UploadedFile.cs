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
    public byte Purpose { get; private set; } = 1;
    public string? Sha256Hash { get; private set; }
    public Guid? OriginCoupleId { get; private set; }
    public Guid? BoundCoupleId { get; private set; }
    public Guid? BoundEntityId { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? DeletedAt { get; private set; }
    public bool IsDeleted { get; private set; }

    public static UploadedFile Create(
        Guid id,
        Guid ownerUserId,
        string originalFileName,
        string storedFileName,
        string contentType,
        long fileSizeBytes,
        string storageProvider,
        string storagePath,
        byte purpose,
        string? sha256Hash,
        Guid? originCoupleId,
        DateTime createdAt)
    {
        return new UploadedFile
        {
            Id = id,
            OwnerUserId = ownerUserId,
            OriginalFileName = originalFileName,
            StoredFileName = storedFileName,
            ContentType = contentType,
            FileSizeBytes = fileSizeBytes,
            StorageProvider = storageProvider,
            StoragePath = storagePath,
            PublicUrl = null,
            Purpose = purpose,
            Sha256Hash = sha256Hash,
            OriginCoupleId = originCoupleId,
            CreatedAt = createdAt,
            IsDeleted = false
        };
    }

    public void MarkBound(Guid? coupleId, Guid entityId)
    {
        BoundCoupleId = coupleId;
        BoundEntityId = entityId;
    }

    public void SoftDelete(DateTime deletedAt)
    {
        IsDeleted = true;
        DeletedAt = deletedAt;
    }
}
