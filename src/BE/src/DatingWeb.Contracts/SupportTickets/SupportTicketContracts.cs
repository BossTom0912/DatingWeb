using DatingWeb.Contracts.Common;

namespace DatingWeb.Contracts.SupportTickets;

public sealed record CreateSupportTicketRequest(
    string Subject,
    string Message,
    string? Priority = "Normal",
    Guid? AttachmentFileId = null);

public sealed record ReplySupportTicketRequest(
    string Message,
    Guid? AttachmentFileId = null);

public sealed record SupportTicketMessageResponse(
    Guid Id,
    Guid TicketId,
    Guid SenderUserId,
    string SenderDisplayName,
    bool IsStaff,
    string Message,
    Guid? AttachmentFileId,
    string? AttachmentUrl,
    DateTime CreatedAt);

public sealed record SupportTicketSummaryResponse(
    Guid Id,
    Guid UserId,
    string UserDisplayName,
    string UserEmail,
    string Subject,
    string Status,
    string Priority,
    Guid? AssignedManagerId,
    string? AssignedManagerName,
    int MessageCount,
    DateTime? LastRepliedAt,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    DateTime? ResolvedAt,
    DateTime? ClosedAt,
    string RowVersion);

public sealed record SupportTicketDetailResponse(
    Guid Id,
    Guid UserId,
    string UserDisplayName,
    string UserEmail,
    string Subject,
    string Status,
    string Priority,
    Guid? AssignedManagerId,
    string? AssignedManagerName,
    DateTime? LastRepliedAt,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    DateTime? ResolvedAt,
    DateTime? ClosedAt,
    string RowVersion,
    IReadOnlyList<SupportTicketMessageResponse> Messages);

public sealed class SupportTicketQuery : PagedQuery
{
    public string? Status { get; set; }
    public string? Priority { get; set; }
    public bool AssignedToMe { get; set; }
    public bool UnassignedOnly { get; set; }
    public string? Search { get; set; }
}

public sealed record AssignSupportTicketRequest(
    Guid? AssignedManagerId,
    string? ExpectedRowVersion = null);

public sealed record UpdateSupportTicketRequest(
    string? Status = null,
    string? Priority = null,
    string? ExpectedRowVersion = null);
