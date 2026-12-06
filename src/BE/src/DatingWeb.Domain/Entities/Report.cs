using DatingWeb.Domain.Common;
using DatingWeb.Domain.Enums;

namespace DatingWeb.Domain.Entities;

public sealed class Report : Entity
{
    public const int MaxReasonCodeLength = 80;
    public const int MaxDescriptionLength = 1000;
    public const int MaxResolutionNoteLength = 1000;

    public Guid ReporterUserId { get; private set; }
    public ReportTargetType TargetType { get; private set; }
    public Guid TargetId { get; private set; }
    public string ReasonCode { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public ReportStatus Status { get; private set; } = ReportStatus.Pending;
    public Guid? AssignedManagerId { get; private set; }
    public string? ResolutionNote { get; private set; }
    public Guid? ResolvedByUserId { get; private set; }
    public DateTime? ResolvedAt { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public static Report Create(
        Guid reporterUserId,
        ReportTargetType targetType,
        Guid targetId,
        string reasonCode,
        string? description,
        DateTime createdAtUtc)
    {
        if (reporterUserId == Guid.Empty)
        {
            throw new InvalidOperationException("Reporter user ID is required.");
        }

        if (!Enum.IsDefined(targetType))
        {
            throw new InvalidOperationException("Report target type is invalid.");
        }

        if (targetId == Guid.Empty)
        {
            throw new InvalidOperationException("Target ID is required.");
        }

        if (string.IsNullOrWhiteSpace(reasonCode))
        {
            throw new InvalidOperationException("Reason code is required.");
        }

        var normalizedReason = reasonCode.Trim().ToUpperInvariant();
        if (normalizedReason.Length > MaxReasonCodeLength)
        {
            throw new InvalidOperationException($"Reason code cannot exceed {MaxReasonCodeLength} characters.");
        }

        var normalizedDescription = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (normalizedDescription is { Length: > MaxDescriptionLength })
        {
            throw new InvalidOperationException($"Description cannot exceed {MaxDescriptionLength} characters.");
        }

        return new Report
        {
            Id = Guid.NewGuid(),
            ReporterUserId = reporterUserId,
            TargetType = targetType,
            TargetId = targetId,
            ReasonCode = normalizedReason,
            Description = normalizedDescription,
            Status = ReportStatus.Pending,
            CreatedAt = EnsureUtc(createdAtUtc),
            UpdatedAt = null
        };
    }

    public void AssignTo(Guid? managerUserId, DateTime updatedAtUtc)
    {
        AssignedManagerId = managerUserId;
        if (managerUserId.HasValue && Status == ReportStatus.Pending)
        {
            Status = ReportStatus.Reviewing;
        }

        UpdatedAt = EnsureUtc(updatedAtUtc);
    }

    public void UpdateStatus(
        ReportStatus newStatus,
        string? resolutionNote,
        Guid actorUserId,
        DateTime updatedAtUtc)
    {
        if (!Enum.IsDefined(newStatus))
        {
            throw new InvalidOperationException("Report status is invalid.");
        }

        var trimmedResolution = string.IsNullOrWhiteSpace(resolutionNote) ? null : resolutionNote.Trim();
        if (trimmedResolution is { Length: > MaxResolutionNoteLength })
        {
            throw new InvalidOperationException($"Resolution note cannot exceed {MaxResolutionNoteLength} characters.");
        }

        Status = newStatus;
        UpdatedAt = EnsureUtc(updatedAtUtc);

        if (newStatus is ReportStatus.Resolved or ReportStatus.Rejected)
        {
            ResolutionNote = trimmedResolution;
            ResolvedByUserId = actorUserId;
            ResolvedAt = EnsureUtc(updatedAtUtc);
        }
        else
        {
            ResolutionNote = null;
            ResolvedByUserId = null;
            ResolvedAt = null;
        }
    }

    public void AdvanceRowVersionForNonSqlProvider()
    {
        RowVersion = Guid.NewGuid().ToByteArray()[..8];
    }

    private static DateTime EnsureUtc(DateTime value)
    {
        return value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };
    }
}
