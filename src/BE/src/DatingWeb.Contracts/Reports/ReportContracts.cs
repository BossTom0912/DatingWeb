using DatingWeb.Contracts.Common;

namespace DatingWeb.Contracts.Reports;

public sealed record CreateReportRequest(
    string TargetType,
    Guid TargetId,
    string ReasonCode,
    string? Description = null);

public sealed record UserReportSummaryResponse(
    Guid Id,
    string TargetType,
    Guid TargetId,
    string ReasonCode,
    string? Description,
    string Status,
    string? ResolutionNote,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    DateTime? ResolvedAt);

public sealed record UserReportDetailResponse(
    Guid Id,
    string TargetType,
    Guid TargetId,
    string? TargetSummary,
    string ReasonCode,
    string? Description,
    string Status,
    string? ResolutionNote,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    DateTime? ResolvedAt);

public sealed class UserReportQuery : PagedQuery
{
    public string? Status { get; set; }
}

public sealed class ManagerReportQuery : PagedQuery
{
    public string? Status { get; set; }
    public string? TargetType { get; set; }
    public bool AssignedToMe { get; set; }
    public bool UnassignedOnly { get; set; }
    public string? Search { get; set; }
}

public sealed record ManagerReportSummaryResponse(
    Guid Id,
    Guid ReporterUserId,
    string ReporterDisplayName,
    string ReporterEmail,
    string TargetType,
    Guid TargetId,
    string? TargetSummary,
    string ReasonCode,
    string? Description,
    string Status,
    Guid? AssignedManagerId,
    string? AssignedManagerName,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    DateTime? ResolvedAt,
    string RowVersion);

public sealed record ReportEvidenceAttachmentResponse(
    Guid FileId,
    string ContentUrl,
    string? Caption);

public sealed record ReportEvidenceResponse(
    string TargetType,
    Guid TargetId,
    string? Title,
    string? Body,
    string? ModerationStatus,
    bool TargetIsDeleted,
    Guid? AuthorUserId,
    string? AuthorDisplayName,
    Guid? CoupleId,
    DateTime? ContentCreatedAt,
    IReadOnlyList<ReportEvidenceAttachmentResponse> Images);

public sealed record ReportNoteResponse(
    Guid Id,
    Guid ManagerUserId,
    string ManagerDisplayName,
    string Note,
    DateTime CreatedAt);

public sealed record ManagerReportDetailResponse(
    Guid Id,
    Guid ReporterUserId,
    string ReporterDisplayName,
    string ReporterEmail,
    string TargetType,
    Guid TargetId,
    string ReasonCode,
    string? Description,
    string Status,
    Guid? AssignedManagerId,
    string? AssignedManagerName,
    string? ResolutionNote,
    Guid? ResolvedByUserId,
    string? ResolvedByName,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    DateTime? ResolvedAt,
    string RowVersion,
    ReportEvidenceResponse Evidence,
    IReadOnlyList<ReportNoteResponse> Notes);

public sealed record AssignReportRequest(
    Guid? AssignedManagerId,
    string? ExpectedRowVersion = null);

public sealed record AddReportNoteRequest(string Note);

public sealed record UpdateReportStatusRequest(
    string Status,
    string? ResolutionNote = null,
    string? ExpectedRowVersion = null);

public sealed record ModerateReportTargetRequest(
    string Action,
    string Reason,
    string? ExpectedRowVersion = null);
