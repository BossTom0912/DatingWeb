using DatingWeb.Contracts.Common;

namespace DatingWeb.Contracts.Memories;

public sealed class MemoryQuery : PagedQuery
{
    public string? Search { get; init; }
    public string? Type { get; init; }
    public bool? IsFavorite { get; init; }
    public string? Visibility { get; init; }
    public DateOnly? FromDate { get; init; }
    public DateOnly? ToDate { get; init; }
    public Guid? CoupleId { get; init; }
}

public sealed record CreateMemoryRequest(
    string? Title,
    string? LocationName,
    decimal? Latitude,
    decimal? Longitude,
    DateOnly? MemoryDate,
    string? Type,
    string? Note = null,
    string? Description = null,
    string? Visibility = null,
    IReadOnlyList<Guid>? FileIds = null);

public sealed record UpdateMemoryRequest(
    string? Title,
    string? LocationName,
    decimal? Latitude,
    decimal? Longitude,
    DateOnly? MemoryDate,
    string? Type,
    string? Note = null,
    string? Description = null,
    string? Visibility = null,
    IReadOnlyList<Guid>? FileIds = null);

public sealed record FavoriteMemoryRequest(bool? IsFavorite = null);

public sealed record MemoryImageResponse(
    Guid Id,
    Guid FileId,
    string ContentUrl,
    string OriginalFileName,
    string ContentType,
    long FileSizeBytes,
    int SortOrder,
    string? Caption);

public sealed record MemorySummaryResponse(
    Guid Id,
    Guid CoupleId,
    string Title,
    string? LocationName,
    decimal? Latitude,
    decimal? Longitude,
    DateOnly MemoryDate,
    string Type,
    string? Note,
    bool IsFavorite,
    string Visibility,
    string Status,
    Guid CreatedByUserId,
    Guid? UpdatedByUserId,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    int ImageCount,
    string? CoverImageUrl,
    IReadOnlyList<MemoryImageResponse> Images);

public sealed record MemoryDetailResponse(
    Guid Id,
    Guid CoupleId,
    string Title,
    string? LocationName,
    decimal? Latitude,
    decimal? Longitude,
    DateOnly MemoryDate,
    string Type,
    string? Note,
    bool IsFavorite,
    string Visibility,
    string Status,
    Guid CreatedByUserId,
    Guid? UpdatedByUserId,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    IReadOnlyList<MemoryImageResponse> Images);
