using DatingWeb.Domain.Common;
using DatingWeb.Domain.Enums;

namespace DatingWeb.Domain.Entities;

public sealed class Memory : AuditableEntity
{
    public Guid CoupleId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string? LocationName { get; private set; }
    public decimal? Latitude { get; private set; }
    public decimal? Longitude { get; private set; }
    public DateOnly MemoryDate { get; private set; }
    public MemoryType Type { get; private set; }
    public string? Description { get; private set; }
    public bool IsFavorite { get; private set; }
    public MemoryVisibility Visibility { get; private set; } = MemoryVisibility.CoupleOnly;
    public MemoryStatus Status { get; private set; } = MemoryStatus.Active;
    public Guid? ModeratedByUserId { get; private set; }
    public DateTime? ModeratedAt { get; private set; }
    public string? ModerationReason { get; private set; }
    public Guid CreatedByUserId { get; private set; }
    public Guid? UpdatedByUserId { get; private set; }

    public static Memory Create(
        Guid coupleId,
        string title,
        string? locationName,
        decimal? latitude,
        decimal? longitude,
        DateOnly memoryDate,
        MemoryType type,
        string? description,
        MemoryVisibility visibility,
        Guid createdByUserId,
        DateTime createdAt)
    {
        ValidateInvariants(latitude, longitude, visibility);

        return new Memory
        {
            Id = Guid.NewGuid(),
            CoupleId = coupleId,
            Title = title,
            LocationName = locationName,
            Latitude = latitude,
            Longitude = longitude,
            MemoryDate = memoryDate,
            Type = type,
            Description = description,
            IsFavorite = false,
            Visibility = visibility,
            Status = MemoryStatus.Active,
            CreatedByUserId = createdByUserId,
            CreatedAt = createdAt,
            IsDeleted = false
        };
    }

    public void Update(
        string title,
        string? locationName,
        decimal? latitude,
        decimal? longitude,
        DateOnly memoryDate,
        MemoryType type,
        string? description,
        MemoryVisibility visibility,
        Guid updatedByUserId,
        DateTime updatedAt)
    {
        ValidateInvariants(latitude, longitude, visibility);

        Title = title;
        LocationName = locationName;
        Latitude = latitude;
        Longitude = longitude;
        MemoryDate = memoryDate;
        Type = type;
        Description = description;
        Visibility = visibility;
        UpdatedByUserId = updatedByUserId;
        UpdatedAt = updatedAt;
    }

    public void SetFavorite(bool isFavorite, Guid updatedByUserId, DateTime updatedAt)
    {
        IsFavorite = isFavorite;
        UpdatedByUserId = updatedByUserId;
        UpdatedAt = updatedAt;
    }

    public void SoftDelete(Guid deletedByUserId, DateTime deletedAt)
    {
        IsDeleted = true;
        DeletedAt = deletedAt;
        UpdatedByUserId = deletedByUserId;
        UpdatedAt = deletedAt;
    }

    public void SetModerationStatus(
        MemoryStatus newStatus,
        string? reason,
        Guid moderatorUserId,
        DateTime moderatedAtUtc)
    {
        if (newStatus is not (MemoryStatus.Active or MemoryStatus.Hidden))
        {
            throw new InvalidOperationException("Moderation status must be Active or Hidden.");
        }

        var trimmedReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (trimmedReason is { Length: > 500 })
        {
            throw new InvalidOperationException("Moderation reason cannot exceed 500 characters.");
        }

        Status = newStatus;
        ModeratedByUserId = moderatorUserId;
        ModeratedAt = moderatedAtUtc;
        ModerationReason = trimmedReason;
        UpdatedByUserId = moderatorUserId;
        UpdatedAt = moderatedAtUtc;
    }

    private static void ValidateInvariants(decimal? latitude, decimal? longitude, MemoryVisibility visibility)
    {
        if (latitude.HasValue != longitude.HasValue)
        {
            throw new InvalidOperationException("Latitude and longitude must both be provided or both be null.");
        }

        if (latitude.HasValue && (latitude.Value < -90m || latitude.Value > 90m))
        {
            throw new InvalidOperationException("Latitude must be between -90 and 90.");
        }

        if (longitude.HasValue && (longitude.Value < -180m || longitude.Value > 180m))
        {
            throw new InvalidOperationException("Longitude must be between -180 and 180.");
        }

        if (visibility == MemoryVisibility.Public)
        {
            throw new InvalidOperationException("Public visibility is not supported in Phase 2.");
        }
    }
}
