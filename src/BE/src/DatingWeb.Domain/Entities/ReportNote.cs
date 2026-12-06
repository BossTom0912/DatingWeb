using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class ReportNote : Entity
{
    public const int MaxNoteLength = 1000;

    public Guid ReportId { get; private set; }
    public Guid ManagerUserId { get; private set; }
    public string Note { get; private set; } = string.Empty;
    public DateTime CreatedAt { get; private set; }

    public static ReportNote Create(
        Guid reportId,
        Guid managerUserId,
        string note,
        DateTime createdAtUtc)
    {
        if (reportId == Guid.Empty)
        {
            throw new InvalidOperationException("Report ID is required.");
        }

        if (managerUserId == Guid.Empty)
        {
            throw new InvalidOperationException("Manager user ID is required.");
        }

        if (string.IsNullOrWhiteSpace(note))
        {
            throw new InvalidOperationException("Report note is required.");
        }

        var trimmed = note.Trim();
        if (trimmed.Length > MaxNoteLength)
        {
            throw new InvalidOperationException($"Report note cannot exceed {MaxNoteLength} characters.");
        }

        return new ReportNote
        {
            Id = Guid.NewGuid(),
            ReportId = reportId,
            ManagerUserId = managerUserId,
            Note = trimmed,
            CreatedAt = createdAtUtc.Kind == DateTimeKind.Utc
                ? createdAtUtc
                : DateTime.SpecifyKind(createdAtUtc.ToUniversalTime(), DateTimeKind.Utc)
        };
    }
}
