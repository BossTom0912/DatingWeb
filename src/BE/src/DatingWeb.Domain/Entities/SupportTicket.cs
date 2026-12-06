using DatingWeb.Domain.Common;
using DatingWeb.Domain.Enums;

namespace DatingWeb.Domain.Entities;

public sealed class SupportTicket : Entity
{
    public const int MaxSubjectLength = 200;

    public Guid UserId { get; private set; }
    public string Subject { get; private set; } = string.Empty;
    public SupportTicketStatus Status { get; private set; } = SupportTicketStatus.Open;
    public SupportTicketPriority Priority { get; private set; } = SupportTicketPriority.Normal;
    public Guid? AssignedManagerId { get; private set; }
    public DateTime? ResolvedAt { get; private set; }
    public DateTime? ClosedAt { get; private set; }
    public Guid? ClosedByUserId { get; private set; }
    public DateTime? LastRepliedAt { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public static SupportTicket Create(
        Guid userId,
        string subject,
        SupportTicketPriority priority,
        DateTime createdAtUtc)
    {
        if (userId == Guid.Empty)
        {
            throw new InvalidOperationException("User ID is required.");
        }

        if (string.IsNullOrWhiteSpace(subject))
        {
            throw new InvalidOperationException("Ticket subject is required.");
        }

        var trimmedSubject = subject.Trim();
        if (trimmedSubject.Length > MaxSubjectLength)
        {
            throw new InvalidOperationException($"Ticket subject cannot exceed {MaxSubjectLength} characters.");
        }

        if (!Enum.IsDefined(priority))
        {
            throw new InvalidOperationException("Support ticket priority is invalid.");
        }

        var utc = EnsureUtc(createdAtUtc);

        return new SupportTicket
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Subject = trimmedSubject,
            Status = SupportTicketStatus.Open,
            Priority = priority,
            LastRepliedAt = utc,
            CreatedAt = utc,
            UpdatedAt = null
        };
    }

    public void AssignTo(Guid? managerUserId, DateTime updatedAtUtc)
    {
        AssignedManagerId = managerUserId;
        if (managerUserId.HasValue && Status == SupportTicketStatus.Open)
        {
            Status = SupportTicketStatus.InProgress;
        }

        UpdatedAt = EnsureUtc(updatedAtUtc);
    }

    public void RecordReply(DateTime repliedAtUtc, bool isStaffReply)
    {
        var utc = EnsureUtc(repliedAtUtc);
        LastRepliedAt = utc;
        UpdatedAt = utc;

        if (isStaffReply && Status == SupportTicketStatus.Open)
        {
            Status = SupportTicketStatus.InProgress;
        }
        else if (!isStaffReply && Status == SupportTicketStatus.Resolved)
        {
            Status = SupportTicketStatus.InProgress;
            ResolvedAt = null;
        }
    }

    public void UpdateStatusAndPriority(
        SupportTicketStatus? newStatus,
        SupportTicketPriority? newPriority,
        Guid actorUserId,
        DateTime updatedAtUtc)
    {
        var utc = EnsureUtc(updatedAtUtc);

        if (newPriority.HasValue)
        {
            if (!Enum.IsDefined(newPriority.Value))
            {
                throw new InvalidOperationException("Support ticket priority is invalid.");
            }

            Priority = newPriority.Value;
        }

        if (newStatus.HasValue)
        {
            if (!Enum.IsDefined(newStatus.Value))
            {
                throw new InvalidOperationException("Support ticket status is invalid.");
            }

            Status = newStatus.Value;
            if (newStatus.Value == SupportTicketStatus.Resolved)
            {
                ResolvedAt = utc;
                ClosedAt = null;
                ClosedByUserId = null;
            }
            else if (newStatus.Value == SupportTicketStatus.Closed)
            {
                ClosedAt = utc;
                ClosedByUserId = actorUserId;
            }
            else
            {
                ResolvedAt = null;
                ClosedAt = null;
                ClosedByUserId = null;
            }
        }

        UpdatedAt = utc;
    }

    public void Close(Guid closedByUserId, DateTime closedAtUtc)
    {
        var utc = EnsureUtc(closedAtUtc);
        Status = SupportTicketStatus.Closed;
        ClosedAt = utc;
        ClosedByUserId = closedByUserId;
        UpdatedAt = utc;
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
