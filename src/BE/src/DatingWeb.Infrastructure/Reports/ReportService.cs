using System.Text.Json;
using DatingWeb.Application.Common;
using DatingWeb.Application.Reports;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Reports;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DatingWeb.Infrastructure.Reports;

public sealed class ReportService : IReportService
{
    private const byte ModerationNotificationType = 11;

    private readonly DatingWebDbContext _dbContext;
    private readonly PagingOptions _pagingOptions;
    private readonly TimeProvider _timeProvider;
    private readonly IAuditWriter _auditWriter;
    private readonly INotificationWriter _notificationWriter;
    private readonly IDbExceptionMapper _dbExceptionMapper;
    private readonly IRealtimeCoupleNotifier? _realtimeNotifier;

    public ReportService(
        DatingWebDbContext dbContext,
        PagingOptions pagingOptions,
        TimeProvider timeProvider,
        IAuditWriter auditWriter,
        INotificationWriter notificationWriter,
        IDbExceptionMapper dbExceptionMapper,
        IRealtimeCoupleNotifier? realtimeNotifier = null)
    {
        _dbContext = dbContext;
        _pagingOptions = pagingOptions;
        _timeProvider = timeProvider;
        _auditWriter = auditWriter;
        _notificationWriter = notificationWriter;
        _dbExceptionMapper = dbExceptionMapper;
        _realtimeNotifier = realtimeNotifier;
    }

    public async Task<ApplicationResult<UserReportDetailResponse>> CreateAsync(
        Guid reporterUserId,
        CreateReportRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!TryParseTargetType(request.TargetType, out var targetType))
        {
            return ApplicationResult<UserReportDetailResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "TargetType must be Memory, Diary, User, or Other.",
                "targetType");
        }

        if (request.TargetId == Guid.Empty)
        {
            return ApplicationResult<UserReportDetailResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "TargetId is required.",
                "targetId");
        }

        if (string.IsNullOrWhiteSpace(request.ReasonCode))
        {
            return ApplicationResult<UserReportDetailResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "ReasonCode is required.",
                "reasonCode");
        }

        var normalizedReason = request.ReasonCode.Trim().ToUpperInvariant();
        if (normalizedReason.Length > Report.MaxReasonCodeLength)
        {
            return ApplicationResult<UserReportDetailResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationMaxLength,
                $"ReasonCode cannot exceed {Report.MaxReasonCodeLength} characters.",
                "reasonCode");
        }

        var normalizedDescription = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        if (normalizedDescription is { Length: > Report.MaxDescriptionLength })
        {
            return ApplicationResult<UserReportDetailResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationMaxLength,
                $"Description cannot exceed {Report.MaxDescriptionLength} characters.",
                "description");
        }

        // BOLA: Verify target exists and is visible to reporter (404 on invisible / foreign couple / partner private)
        var (isVisible, targetSummary) = await ResolveVisibleTargetForReporterAsync(
            reporterUserId,
            targetType,
            request.TargetId,
            cancellationToken);

        if (!isVisible)
        {
            return ApplicationResult<UserReportDetailResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.ReportTargetNotFound,
                "Report target was not found.");
        }

        var duplicateOpen = await _dbContext.Reports
            .AsNoTracking()
            .AnyAsync(
                r => r.ReporterUserId == reporterUserId
                    && r.TargetType == targetType
                    && r.TargetId == request.TargetId
                    && (r.Status == ReportStatus.Pending || r.Status == ReportStatus.Reviewing),
                cancellationToken);

        if (duplicateOpen)
        {
            return ApplicationResult<UserReportDetailResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.ReportDuplicateOpen,
                "You already have an open report for this target.");
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var report = Report.Create(
            reporterUserId,
            targetType,
            request.TargetId,
            normalizedReason,
            normalizedDescription,
            now);

        if (!_dbContext.Database.IsSqlServer())
        {
            report.AdvanceRowVersionForNonSqlProvider();
        }

        _dbContext.Reports.Add(report);
        _auditWriter.Stage(
            reporterUserId,
            "Report.Created",
            "Report",
            report.Id,
            null,
            JsonSerializer.Serialize(new
            {
                TargetType = report.TargetType.ToString(),
                report.TargetId,
                report.ReasonCode
            }),
            eventId: Guid.NewGuid());

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex is not DbUpdateConcurrencyException && _dbExceptionMapper.GetStatusCode(ex) == ApplicationResultStatus.Conflict)
        {
            return ApplicationResult<UserReportDetailResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.ReportDuplicateOpen,
                "You already have an open report for this target.");
        }

        return ApplicationResult<UserReportDetailResponse>.Success(
            new UserReportDetailResponse(
                report.Id,
                report.TargetType.ToString(),
                report.TargetId,
                targetSummary,
                report.ReasonCode,
                report.Description,
                report.Status.ToString(),
                report.ResolutionNote,
                UtcDateTimeHelper.NormalizeUtc(report.CreatedAt),
                UtcDateTimeHelper.NormalizeUtc(report.UpdatedAt),
                UtcDateTimeHelper.NormalizeUtc(report.ResolvedAt)),
            ApplicationResultStatus.Created);
    }

    public async Task<ApplicationResult<PagedResult<UserReportSummaryResponse>>> ListMyAsync(
        Guid reporterUserId,
        UserReportQuery query,
        CancellationToken cancellationToken = default)
    {
        var pagingError = _pagingOptions.Validate(query.PageNumber, query.PageSize);
        if (pagingError is not null)
        {
            return ApplicationResult<PagedResult<UserReportSummaryResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                pagingError.Code,
                pagingError.Message);
        }

        ReportStatus? statusFilter = null;
        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            if (!TryParseStatus(query.Status, out var parsedStatus))
            {
                return ApplicationResult<PagedResult<UserReportSummaryResponse>>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.ValidationInvalidFormat,
                    "Status must be Pending, Reviewing, Resolved, or Rejected.",
                    "status");
            }

            statusFilter = parsedStatus;
        }

        var baseQuery = _dbContext.Reports
            .AsNoTracking()
            .Where(r => r.ReporterUserId == reporterUserId);

        if (statusFilter.HasValue)
        {
            baseQuery = baseQuery.Where(r => r.Status == statusFilter.Value);
        }

        var totalItems = await baseQuery.CountAsync(cancellationToken);
        var rows = await baseQuery
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .ToPagedListAsync(query.PageNumber, query.PageSize, totalItems, cancellationToken);

        var items = rows.Select(r => new UserReportSummaryResponse(
            r.Id,
            r.TargetType.ToString(),
            r.TargetId,
            r.ReasonCode,
            r.Description,
            r.Status.ToString(),
            r.ResolutionNote,
            UtcDateTimeHelper.NormalizeUtc(r.CreatedAt),
            UtcDateTimeHelper.NormalizeUtc(r.UpdatedAt),
            UtcDateTimeHelper.NormalizeUtc(r.ResolvedAt))).ToArray();

        return ApplicationResult<PagedResult<UserReportSummaryResponse>>.Success(
            PagedResult<UserReportSummaryResponse>.Create(items, query.PageNumber, query.PageSize, totalItems));
    }

    public async Task<ApplicationResult<UserReportDetailResponse>> GetMyByIdAsync(
        Guid reporterUserId,
        Guid reportId,
        CancellationToken cancellationToken = default)
    {
        var report = await _dbContext.Reports
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == reportId && r.ReporterUserId == reporterUserId, cancellationToken);

        if (report is null)
        {
            return ApplicationResult<UserReportDetailResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.ReportNotFound,
                "Report was not found.");
        }

        var summaries = await LoadTargetSummariesAsync([(report.TargetType, report.TargetId)], cancellationToken);
        summaries.TryGetValue((report.TargetType, report.TargetId), out var targetSummary);

        // Strictly NEVER return internal ReportNotes on user-facing endpoints.
        return ApplicationResult<UserReportDetailResponse>.Success(
            new UserReportDetailResponse(
                report.Id,
                report.TargetType.ToString(),
                report.TargetId,
                targetSummary,
                report.ReasonCode,
                report.Description,
                report.Status.ToString(),
                report.ResolutionNote,
                UtcDateTimeHelper.NormalizeUtc(report.CreatedAt),
                UtcDateTimeHelper.NormalizeUtc(report.UpdatedAt),
                UtcDateTimeHelper.NormalizeUtc(report.ResolvedAt)));
    }

    public async Task<ApplicationResult<PagedResult<ManagerReportSummaryResponse>>> ListForManagerAsync(
        Guid managerUserId,
        ManagerReportQuery query,
        CancellationToken cancellationToken = default)
    {
        var pagingError = _pagingOptions.Validate(query.PageNumber, query.PageSize);
        if (pagingError is not null)
        {
            return ApplicationResult<PagedResult<ManagerReportSummaryResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                pagingError.Code,
                pagingError.Message);
        }

        ReportStatus? statusFilter = null;
        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            if (!TryParseStatus(query.Status, out var parsedStatus))
            {
                return ApplicationResult<PagedResult<ManagerReportSummaryResponse>>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.ValidationInvalidFormat,
                    "Status must be Pending, Reviewing, Resolved, or Rejected.",
                    "status");
            }
            statusFilter = parsedStatus;
        }

        ReportTargetType? targetTypeFilter = null;
        if (!string.IsNullOrWhiteSpace(query.TargetType))
        {
            if (!TryParseTargetType(query.TargetType, out var parsedType))
            {
                return ApplicationResult<PagedResult<ManagerReportSummaryResponse>>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.ValidationInvalidFormat,
                    "TargetType must be Memory, Diary, User, or Other.",
                    "targetType");
            }
            targetTypeFilter = parsedType;
        }

        var baseQuery = _dbContext.Reports.AsNoTracking().AsQueryable();

        if (statusFilter.HasValue)
        {
            baseQuery = baseQuery.Where(r => r.Status == statusFilter.Value);
        }

        if (targetTypeFilter.HasValue)
        {
            baseQuery = baseQuery.Where(r => r.TargetType == targetTypeFilter.Value);
        }

        if (query.AssignedToMe)
        {
            baseQuery = baseQuery.Where(r => r.AssignedManagerId == managerUserId);
        }
        else if (query.UnassignedOnly)
        {
            baseQuery = baseQuery.Where(r => r.AssignedManagerId == null);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            var matchingReporterIds = await (
                from u in _dbContext.Users.AsNoTracking()
                join p in _dbContext.UserProfiles.AsNoTracking() on u.Id equals p.UserId into pj
                from profile in pj.DefaultIfEmpty()
                where u.Email.Contains(term)
                    || u.UserName.Contains(term)
                    || (profile != null && profile.DisplayName.Contains(term))
                select u.Id)
                .Take(200)
                .ToListAsync(cancellationToken);

            baseQuery = baseQuery.Where(r =>
                r.ReasonCode.Contains(term)
                || (r.Description != null && r.Description.Contains(term))
                || matchingReporterIds.Contains(r.ReporterUserId));
        }

        var totalItems = await baseQuery.CountAsync(cancellationToken);
        var rows = await baseQuery
            .OrderBy(r => r.Status == ReportStatus.Pending ? 0 : r.Status == ReportStatus.Reviewing ? 1 : 2)
            .ThenByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .ToPagedListAsync(query.PageNumber, query.PageSize, totalItems, cancellationToken);

        var items = await MapManagerSummariesAsync(rows, cancellationToken);

        return ApplicationResult<PagedResult<ManagerReportSummaryResponse>>.Success(
            PagedResult<ManagerReportSummaryResponse>.Create(items, query.PageNumber, query.PageSize, totalItems));
    }

    public async Task<ApplicationResult<ManagerReportDetailResponse>> GetDetailForManagerAsync(
        Guid managerUserId,
        Guid reportId,
        CancellationToken cancellationToken = default)
    {
        var report = await _dbContext.Reports
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == reportId, cancellationToken);

        if (report is null)
        {
            return ApplicationResult<ManagerReportDetailResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.ReportNotFound,
                "Report was not found.");
        }

        var detail = await BuildManagerDetailAsync(report, cancellationToken);

        // Audit manager opening report evidence (never log private body text in AuditLogs).
        _auditWriter.Stage(
            managerUserId,
            "Report.EvidenceViewed",
            "Report",
            report.Id,
            null,
            JsonSerializer.Serialize(new
            {
                TargetType = report.TargetType.ToString(),
                report.TargetId,
                Status = report.Status.ToString()
            }),
            eventId: Guid.NewGuid());
        await _dbContext.SaveChangesAsync(cancellationToken);

        return ApplicationResult<ManagerReportDetailResponse>.Success(detail);
    }

    public async Task<ApplicationResult<ManagerReportDetailResponse>> AssignAsync(
        Guid managerUserId,
        Guid reportId,
        AssignReportRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!TryParseRowVersion(request.ExpectedRowVersion, out var expectedRowVersion))
        {
            return ApplicationResult<ManagerReportDetailResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "ExpectedRowVersion must be a valid base64 string.",
                "expectedRowVersion");
        }

        var report = await _dbContext.Reports
            .FirstOrDefaultAsync(r => r.Id == reportId, cancellationToken);

        if (report is null)
        {
            return ApplicationResult<ManagerReportDetailResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.ReportNotFound,
                "Report was not found.");
        }

        if (expectedRowVersion is not null && !report.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return ApplicationResult<ManagerReportDetailResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.ReportConcurrencyConflict,
                "Report was updated by another user. Please refresh and try again.");
        }

        if (request.AssignedManagerId.HasValue)
        {
            var assigneeValid = await IsEligibleReportManagerAsync(request.AssignedManagerId.Value, cancellationToken);
            if (!assigneeValid)
            {
                return ApplicationResult<ManagerReportDetailResponse>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.UserInvalidStatus,
                    "Assigned manager must be an active user with report management permission.",
                    "assignedManagerId");
            }
        }

        var oldSnapshot = JsonSerializer.Serialize(new
        {
            report.AssignedManagerId,
            Status = report.Status.ToString()
        });

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        report.AssignTo(request.AssignedManagerId, now);

        if (expectedRowVersion is not null)
        {
            _dbContext.Entry(report).Property(r => r.RowVersion).OriginalValue = expectedRowVersion;
        }

        if (!_dbContext.Database.IsSqlServer())
        {
            report.AdvanceRowVersionForNonSqlProvider();
        }

        _auditWriter.Stage(
            managerUserId,
            "Report.Assigned",
            "Report",
            report.Id,
            oldSnapshot,
            JsonSerializer.Serialize(new
            {
                report.AssignedManagerId,
                Status = report.Status.ToString()
            }),
            eventId: Guid.NewGuid());

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApplicationResult<ManagerReportDetailResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.ReportConcurrencyConflict,
                "Report was updated by another user. Please refresh and try again.");
        }

        var detail = await BuildManagerDetailAsync(report, cancellationToken);
        return ApplicationResult<ManagerReportDetailResponse>.Success(detail);
    }

    public async Task<ApplicationResult<ReportNoteResponse>> AddNoteAsync(
        Guid managerUserId,
        Guid reportId,
        AddReportNoteRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Note))
        {
            return ApplicationResult<ReportNoteResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "Note content is required.",
                "note");
        }

        var trimmed = request.Note.Trim();
        if (trimmed.Length > ReportNote.MaxNoteLength)
        {
            return ApplicationResult<ReportNoteResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationMaxLength,
                $"Note cannot exceed {ReportNote.MaxNoteLength} characters.",
                "note");
        }

        var reportExists = await _dbContext.Reports
            .AsNoTracking()
            .AnyAsync(r => r.Id == reportId, cancellationToken);

        if (!reportExists)
        {
            return ApplicationResult<ReportNoteResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.ReportNotFound,
                "Report was not found.");
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var note = ReportNote.Create(reportId, managerUserId, trimmed, now);
        _dbContext.ReportNotes.Add(note);

        _auditWriter.Stage(
            managerUserId,
            "Report.NoteAdded",
            "Report",
            reportId,
            null,
            JsonSerializer.Serialize(new { NoteId = note.Id, Length = trimmed.Length }),
            eventId: Guid.NewGuid());

        await _dbContext.SaveChangesAsync(cancellationToken);

        var names = await LoadUserSummariesAsync([managerUserId], cancellationToken);
        var managerName = names.TryGetValue(managerUserId, out var u) ? u.DisplayName : "Staff";

        return ApplicationResult<ReportNoteResponse>.Success(
            new ReportNoteResponse(
                note.Id,
                note.ManagerUserId,
                managerName,
                note.Note,
                UtcDateTimeHelper.NormalizeUtc(note.CreatedAt)),
            ApplicationResultStatus.Created);
    }

    public async Task<ApplicationResult<ManagerReportDetailResponse>> UpdateStatusAsync(
        Guid managerUserId,
        Guid reportId,
        UpdateReportStatusRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!TryParseStatus(request.Status, out var newStatus))
        {
            return ApplicationResult<ManagerReportDetailResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "Status must be Pending, Reviewing, Resolved, or Rejected.",
                "status");
        }

        if (!TryParseRowVersion(request.ExpectedRowVersion, out var expectedRowVersion))
        {
            return ApplicationResult<ManagerReportDetailResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "ExpectedRowVersion must be a valid base64 string.",
                "expectedRowVersion");
        }

        var trimmedResolution = string.IsNullOrWhiteSpace(request.ResolutionNote)
            ? null
            : request.ResolutionNote.Trim();
        if (trimmedResolution is { Length: > Report.MaxResolutionNoteLength })
        {
            return ApplicationResult<ManagerReportDetailResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationMaxLength,
                $"ResolutionNote cannot exceed {Report.MaxResolutionNoteLength} characters.",
                "resolutionNote");
        }

        if (newStatus is ReportStatus.Resolved or ReportStatus.Rejected && trimmedResolution is null)
        {
            return ApplicationResult<ManagerReportDetailResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "ResolutionNote is required when resolving or rejecting a report.",
                "resolutionNote");
        }

        var report = await _dbContext.Reports
            .FirstOrDefaultAsync(r => r.Id == reportId, cancellationToken);

        if (report is null)
        {
            return ApplicationResult<ManagerReportDetailResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.ReportNotFound,
                "Report was not found.");
        }

        if (expectedRowVersion is not null && !report.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return ApplicationResult<ManagerReportDetailResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.ReportConcurrencyConflict,
                "Report was updated by another user. Please refresh and try again.");
        }

        if (!IsValidStatusTransition(report.Status, newStatus))
        {
            return ApplicationResult<ManagerReportDetailResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.ReportInvalidStatusTransition,
                $"Cannot transition report from {report.Status} to {newStatus}.");
        }

        var oldSnapshot = JsonSerializer.Serialize(new
        {
            Status = report.Status.ToString(),
            report.ResolutionNote
        });

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        report.UpdateStatus(newStatus, trimmedResolution, managerUserId, now);

        if (expectedRowVersion is not null)
        {
            _dbContext.Entry(report).Property(r => r.RowVersion).OriginalValue = expectedRowVersion;
        }

        if (!_dbContext.Database.IsSqlServer())
        {
            report.AdvanceRowVersionForNonSqlProvider();
        }

        var eventId = Guid.NewGuid();
        _auditWriter.Stage(
            managerUserId,
            "Report.StatusUpdated",
            "Report",
            report.Id,
            oldSnapshot,
            JsonSerializer.Serialize(new
            {
                Status = report.Status.ToString(),
                report.ResolutionNote
            }),
            eventId: eventId);

        var shouldNotifyReporter = newStatus is ReportStatus.Resolved or ReportStatus.Rejected;
        if (shouldNotifyReporter)
        {
            var statusLabel = newStatus == ReportStatus.Resolved ? "đã được xử lý" : "không được chấp nhận";
            _notificationWriter.StageSingle(
                report.ReporterUserId,
                ModerationNotificationType,
                "Cập nhật báo cáo nội dung",
                $"Báo cáo của bạn ({report.ReasonCode}) {statusLabel}. Ghi chú: {trimmedResolution}",
                JsonSerializer.Serialize(new { reportId = report.Id, status = report.Status.ToString() }),
                eventId);
        }

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApplicationResult<ManagerReportDetailResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.ReportConcurrencyConflict,
                "Report was updated by another user. Please refresh and try again.");
        }

        if (shouldNotifyReporter)
        {
            await _realtimeNotifier.NotifyEventsAsync(
                [report.ReporterUserId],
                [RealtimeCoupleEvents.ReportUpdated, RealtimeCoupleEvents.NotificationChanged],
                new { reportId = report.Id, status = report.Status.ToString() },
                CancellationToken.None);
        }

        var detail = await BuildManagerDetailAsync(report, cancellationToken);
        return ApplicationResult<ManagerReportDetailResponse>.Success(detail);
    }

    public async Task<ApplicationResult<ManagerReportDetailResponse>> ModerateTargetAsync(
        Guid managerUserId,
        Guid reportId,
        ModerateReportTargetRequest request,
        CancellationToken cancellationToken = default)
    {
        var actionNormalized = request.Action?.Trim();
        var isHide = string.Equals(actionNormalized, "Hide", StringComparison.OrdinalIgnoreCase);
        var isRestore = string.Equals(actionNormalized, "Restore", StringComparison.OrdinalIgnoreCase);
        if (!isHide && !isRestore)
        {
            return ApplicationResult<ManagerReportDetailResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "Action must be Hide or Restore.",
                "action");
        }

        var trimmedReason = request.Reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length < 5 || trimmedReason.Length > 500)
        {
            return ApplicationResult<ManagerReportDetailResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationOutOfRange,
                "Moderation reason must be between 5 and 500 characters.",
                "reason");
        }

        if (!TryParseRowVersion(request.ExpectedRowVersion, out var expectedRowVersion))
        {
            return ApplicationResult<ManagerReportDetailResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "ExpectedRowVersion must be a valid base64 string.",
                "expectedRowVersion");
        }

        var report = await _dbContext.Reports
            .FirstOrDefaultAsync(r => r.Id == reportId, cancellationToken);

        if (report is null)
        {
            return ApplicationResult<ManagerReportDetailResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.ReportNotFound,
                "Report was not found.");
        }

        if (expectedRowVersion is not null && !report.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return ApplicationResult<ManagerReportDetailResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.ReportConcurrencyConflict,
                "Report was updated by another user. Please refresh and try again.");
        }

        if (report.TargetType is not (ReportTargetType.Memory or ReportTargetType.Diary))
        {
            return ApplicationResult<ManagerReportDetailResponse>.Failure(
                ApplicationResultStatus.UnprocessableEntity,
                ErrorCodes.ReportModerationTargetUnsupported,
                "Content moderation action only supports Memory and Diary report targets.");
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var eventId = Guid.NewGuid();
        Guid? notifyAuthorUserId = null;

        if (report.TargetType == ReportTargetType.Memory)
        {
            var memory = await _dbContext.Memories
                .FirstOrDefaultAsync(m => m.Id == report.TargetId && !m.IsDeleted, cancellationToken);
            if (memory is null)
            {
                return ApplicationResult<ManagerReportDetailResponse>.Failure(
                    ApplicationResultStatus.NotFound,
                    ErrorCodes.ReportTargetNotFound,
                    "Reported memory was not found or has been deleted.");
            }

            var oldStatus = memory.Status.ToString();
            var nextStatus = isHide ? MemoryStatus.Hidden : MemoryStatus.Active;
            memory.SetModerationStatus(nextStatus, trimmedReason, managerUserId, now);
            notifyAuthorUserId = memory.CreatedByUserId;

            _auditWriter.Stage(
                managerUserId,
                isHide ? "Moderation.Memory.Hidden" : "Moderation.Memory.Restored",
                "Memory",
                memory.Id,
                JsonSerializer.Serialize(new { Status = oldStatus }),
                JsonSerializer.Serialize(new { Status = nextStatus.ToString(), Reason = trimmedReason, ReportId = report.Id }),
                eventId: eventId);
        }
        else
        {
            var note = await _dbContext.DatePlanDiaryNotes
                .FirstOrDefaultAsync(n => n.Id == report.TargetId && !n.IsDeleted, cancellationToken);
            if (note is null)
            {
                return ApplicationResult<ManagerReportDetailResponse>.Failure(
                    ApplicationResultStatus.NotFound,
                    ErrorCodes.ReportTargetNotFound,
                    "Reported diary note was not found or has been deleted.");
            }

            var oldStatus = note.Status.ToString();
            var nextStatus = isHide ? DiaryNoteStatus.Hidden : DiaryNoteStatus.Active;
            note.SetModerationStatus(nextStatus, trimmedReason, managerUserId, now);
            notifyAuthorUserId = note.UserId;

            _auditWriter.Stage(
                managerUserId,
                isHide ? "Moderation.DiaryNote.Hidden" : "Moderation.DiaryNote.Restored",
                "DatePlanDiaryNote",
                note.Id,
                JsonSerializer.Serialize(new { Status = oldStatus }),
                JsonSerializer.Serialize(new { Status = nextStatus.ToString(), Reason = trimmedReason, ReportId = report.Id }),
                eventId: eventId);
        }

        if (report.Status == ReportStatus.Pending)
        {
            report.AssignTo(report.AssignedManagerId ?? managerUserId, now);
        }

        if (expectedRowVersion is not null)
        {
            _dbContext.Entry(report).Property(r => r.RowVersion).OriginalValue = expectedRowVersion;
        }

        if (!_dbContext.Database.IsSqlServer())
        {
            report.AdvanceRowVersionForNonSqlProvider();
        }

        if (notifyAuthorUserId.HasValue)
        {
            var targetLabel = report.TargetType == ReportTargetType.Memory ? "kỷ niệm" : "ghi chú nhật ký";
            var actionText = isHide ? "đã bị tạm ẩn bởi kiểm duyệt viên" : "đã được khôi phục hiển thị";
            _notificationWriter.StageSingle(
                notifyAuthorUserId.Value,
                ModerationNotificationType,
                "Thông báo kiểm duyệt nội dung",
                $"Một {targetLabel} của bạn {actionText}. Lý do: {trimmedReason}",
                JsonSerializer.Serialize(new
                {
                    reportId = report.Id,
                    targetType = report.TargetType.ToString(),
                    targetId = report.TargetId,
                    action = isHide ? "Hidden" : "Restored"
                }),
                eventId);
        }

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApplicationResult<ManagerReportDetailResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.ReportConcurrencyConflict,
                "Report was updated by another user. Please refresh and try again.");
        }

        if (notifyAuthorUserId.HasValue)
        {
            await _realtimeNotifier.NotifyEventsAsync(
                [notifyAuthorUserId.Value],
                [RealtimeCoupleEvents.ContentModerated, RealtimeCoupleEvents.NotificationChanged],
                new
                {
                    targetType = report.TargetType.ToString(),
                    targetId = report.TargetId,
                    action = isHide ? "Hidden" : "Restored"
                },
                CancellationToken.None);
        }

        var detail = await BuildManagerDetailAsync(report, cancellationToken);
        return ApplicationResult<ManagerReportDetailResponse>.Success(detail);
    }

    public async Task<IReadOnlyList<ManagerReportSummaryResponse>> MapManagerSummariesAsync(
        IReadOnlyList<Report> reports,
        CancellationToken cancellationToken = default)
    {
        if (reports.Count == 0)
        {
            return Array.Empty<ManagerReportSummaryResponse>();
        }

        var userIds = reports
            .SelectMany(r => r.AssignedManagerId.HasValue
                ? new[] { r.ReporterUserId, r.AssignedManagerId.Value }
                : new[] { r.ReporterUserId })
            .Distinct()
            .ToArray();

        var users = await LoadUserSummariesAsync(userIds, cancellationToken);
        var targetSummaries = await LoadTargetSummariesAsync(
            reports.Select(r => (r.TargetType, r.TargetId)).Distinct().ToArray(),
            cancellationToken);

        return reports.Select(r =>
        {
            users.TryGetValue(r.ReporterUserId, out var reporter);
            UserSummary? manager = null;
            if (r.AssignedManagerId.HasValue)
            {
                users.TryGetValue(r.AssignedManagerId.Value, out manager);
            }
            targetSummaries.TryGetValue((r.TargetType, r.TargetId), out var targetSummary);

            return new ManagerReportSummaryResponse(
                r.Id,
                r.ReporterUserId,
                reporter?.DisplayName ?? "Unknown",
                reporter?.Email ?? string.Empty,
                r.TargetType.ToString(),
                r.TargetId,
                targetSummary,
                r.ReasonCode,
                r.Description,
                r.Status.ToString(),
                r.AssignedManagerId,
                manager?.DisplayName,
                UtcDateTimeHelper.NormalizeUtc(r.CreatedAt),
                UtcDateTimeHelper.NormalizeUtc(r.UpdatedAt),
                UtcDateTimeHelper.NormalizeUtc(r.ResolvedAt),
                Convert.ToBase64String(r.RowVersion));
        }).ToArray();
    }

    private async Task<ManagerReportDetailResponse> BuildManagerDetailAsync(
        Report report,
        CancellationToken cancellationToken)
    {
        var notes = await _dbContext.ReportNotes
            .AsNoTracking()
            .Where(n => n.ReportId == report.Id)
            .OrderBy(n => n.CreatedAt)
            .ThenBy(n => n.Id)
            .ToListAsync(cancellationToken);

        var evidence = await LoadEvidenceAsync(report.TargetType, report.TargetId, cancellationToken);

        var userIdSet = new HashSet<Guid> { report.ReporterUserId };
        if (report.AssignedManagerId.HasValue) userIdSet.Add(report.AssignedManagerId.Value);
        if (report.ResolvedByUserId.HasValue) userIdSet.Add(report.ResolvedByUserId.Value);
        if (evidence.AuthorUserId.HasValue) userIdSet.Add(evidence.AuthorUserId.Value);
        foreach (var n in notes) userIdSet.Add(n.ManagerUserId);

        var users = await LoadUserSummariesAsync(userIdSet.ToArray(), cancellationToken);

        users.TryGetValue(report.ReporterUserId, out var reporter);
        UserSummary? assigned = null;
        if (report.AssignedManagerId.HasValue) users.TryGetValue(report.AssignedManagerId.Value, out assigned);
        UserSummary? resolvedBy = null;
        if (report.ResolvedByUserId.HasValue) users.TryGetValue(report.ResolvedByUserId.Value, out resolvedBy);

        if (evidence.AuthorUserId.HasValue && users.TryGetValue(evidence.AuthorUserId.Value, out var author))
        {
            evidence = evidence with { AuthorDisplayName = author.DisplayName };
        }

        var noteDtos = notes.Select(n =>
        {
            users.TryGetValue(n.ManagerUserId, out var mgr);
            return new ReportNoteResponse(
                n.Id,
                n.ManagerUserId,
                mgr?.DisplayName ?? "Staff",
                n.Note,
                UtcDateTimeHelper.NormalizeUtc(n.CreatedAt));
        }).ToArray();

        return new ManagerReportDetailResponse(
            report.Id,
            report.ReporterUserId,
            reporter?.DisplayName ?? "Unknown",
            reporter?.Email ?? string.Empty,
            report.TargetType.ToString(),
            report.TargetId,
            report.ReasonCode,
            report.Description,
            report.Status.ToString(),
            report.AssignedManagerId,
            assigned?.DisplayName,
            report.ResolutionNote,
            report.ResolvedByUserId,
            resolvedBy?.DisplayName,
            UtcDateTimeHelper.NormalizeUtc(report.CreatedAt),
            UtcDateTimeHelper.NormalizeUtc(report.UpdatedAt),
            UtcDateTimeHelper.NormalizeUtc(report.ResolvedAt),
            Convert.ToBase64String(report.RowVersion),
            evidence,
            noteDtos);
    }

    private async Task<ReportEvidenceResponse> LoadEvidenceAsync(
        ReportTargetType targetType,
        Guid targetId,
        CancellationToken cancellationToken)
    {
        if (targetType == ReportTargetType.Memory)
        {
            var memory = await _dbContext.Memories
                .AsNoTracking()
                .FirstOrDefaultAsync(m => m.Id == targetId, cancellationToken);

            if (memory is null)
            {
                return new ReportEvidenceResponse(
                    targetType.ToString(), targetId, null, null, null, true, null, null, null, null,
                    Array.Empty<ReportEvidenceAttachmentResponse>());
            }

            var images = await _dbContext.MemoryImages
                .AsNoTracking()
                .Where(mi => mi.MemoryId == memory.Id)
                .OrderBy(mi => mi.SortOrder)
                .ThenBy(mi => mi.Id)
                .Select(mi => new ReportEvidenceAttachmentResponse(
                    mi.FileId,
                    $"/api/files/{mi.FileId}/content",
                    mi.Caption))
                .ToArrayAsync(cancellationToken);

            return new ReportEvidenceResponse(
                targetType.ToString(),
                targetId,
                memory.Title,
                memory.Description,
                memory.Status.ToString(),
                memory.IsDeleted,
                memory.CreatedByUserId,
                null,
                memory.CoupleId,
                UtcDateTimeHelper.NormalizeUtc(memory.CreatedAt),
                images);
        }

        if (targetType == ReportTargetType.Diary)
        {
            var diary = await (
                from dn in _dbContext.DatePlanDiaryNotes.AsNoTracking()
                join dp in _dbContext.DatePlans.AsNoTracking() on dn.DatePlanId equals dp.Id
                where dn.Id == targetId
                select new
                {
                    dn.Id,
                    dn.Content,
                    dn.Mood,
                    dn.Status,
                    dn.IsDeleted,
                    dn.UserId,
                    dn.WrittenAt,
                    PlanTitle = dp.Title,
                    dp.CoupleId,
                    dp.CoverFileId
                })
                .FirstOrDefaultAsync(cancellationToken);

            if (diary is null)
            {
                return new ReportEvidenceResponse(
                    targetType.ToString(), targetId, null, null, null, true, null, null, null, null,
                    Array.Empty<ReportEvidenceAttachmentResponse>());
            }

            IReadOnlyList<ReportEvidenceAttachmentResponse> images = diary.CoverFileId.HasValue
                ? [new ReportEvidenceAttachmentResponse(diary.CoverFileId.Value, $"/api/files/{diary.CoverFileId.Value}/content", "Ảnh bìa kế hoạch hẹn hò")]
                : Array.Empty<ReportEvidenceAttachmentResponse>();

            return new ReportEvidenceResponse(
                targetType.ToString(),
                targetId,
                $"Nhật ký — {diary.PlanTitle}",
                diary.Content,
                diary.Status.ToString(),
                diary.IsDeleted,
                diary.UserId,
                null,
                diary.CoupleId,
                UtcDateTimeHelper.NormalizeUtc(diary.WrittenAt),
                images);
        }

        if (targetType == ReportTargetType.User)
        {
            var user = await (
                from u in _dbContext.Users.AsNoTracking()
                join p in _dbContext.UserProfiles.AsNoTracking() on u.Id equals p.UserId into pj
                from profile in pj.DefaultIfEmpty()
                where u.Id == targetId
                select new
                {
                    u.Id,
                    u.Email,
                    u.UserName,
                    u.Status,
                    u.IsDeleted,
                    u.CreatedAt,
                    DisplayName = profile != null ? profile.DisplayName : u.UserName,
                    Bio = profile != null ? profile.Bio : null
                })
                .FirstOrDefaultAsync(cancellationToken);

            if (user is null)
            {
                return new ReportEvidenceResponse(
                    targetType.ToString(), targetId, null, null, null, true, null, null, null, null,
                    Array.Empty<ReportEvidenceAttachmentResponse>());
            }

            return new ReportEvidenceResponse(
                targetType.ToString(),
                targetId,
                $"{user.DisplayName} ({user.Email})",
                user.Bio,
                user.Status.ToString(),
                user.IsDeleted,
                user.Id,
                user.DisplayName,
                null,
                UtcDateTimeHelper.NormalizeUtc(user.CreatedAt),
                Array.Empty<ReportEvidenceAttachmentResponse>());
        }

        return new ReportEvidenceResponse(
            targetType.ToString(), targetId, "Mục báo cáo khác", null, null, false, null, null, null, null,
            Array.Empty<ReportEvidenceAttachmentResponse>());
    }

    private async Task<(bool IsVisible, string? Summary)> ResolveVisibleTargetForReporterAsync(
        Guid reporterUserId,
        ReportTargetType targetType,
        Guid targetId,
        CancellationToken cancellationToken)
    {
        if (targetType == ReportTargetType.Memory)
        {
            var memory = await _dbContext.Memories
                .AsNoTracking()
                .Where(m => m.Id == targetId && !m.IsDeleted && m.Status == MemoryStatus.Active)
                .Select(m => new { m.Id, m.CoupleId, m.Title, m.Visibility, m.CreatedByUserId })
                .FirstOrDefaultAsync(cancellationToken);

            if (memory is null) return (false, null);

            var isMember = await _dbContext.CoupleMembers
                .AsNoTracking()
                .AnyAsync(cm => cm.CoupleId == memory.CoupleId && cm.UserId == reporterUserId, cancellationToken);

            if (!isMember) return (false, null);

            if (memory.Visibility == MemoryVisibility.Private && memory.CreatedByUserId != reporterUserId)
            {
                return (false, null);
            }

            return (true, memory.Title);
        }

        if (targetType == ReportTargetType.Diary)
        {
            var note = await (
                from dn in _dbContext.DatePlanDiaryNotes.AsNoTracking()
                join dp in _dbContext.DatePlans.AsNoTracking() on dn.DatePlanId equals dp.Id
                where dn.Id == targetId
                    && !dn.IsDeleted
                    && dn.Status == DiaryNoteStatus.Active
                    && !dp.IsDeleted
                select new { dn.Id, dn.UserId, dn.Visibility, dp.CoupleId, dp.Title })
                .FirstOrDefaultAsync(cancellationToken);

            if (note is null) return (false, null);

            var isMember = await _dbContext.CoupleMembers
                .AsNoTracking()
                .AnyAsync(cm => cm.CoupleId == note.CoupleId && cm.UserId == reporterUserId, cancellationToken);

            if (!isMember) return (false, null);

            if (note.Visibility == DiaryVisibility.Private && note.UserId != reporterUserId)
            {
                return (false, null);
            }

            return (true, $"Nhật ký — {note.Title}");
        }

        if (targetType == ReportTargetType.User)
        {
            if (targetId == reporterUserId) return (false, null);

            // BOLA: restrict User reports to current/former couple partners or users with couple invitation history.
            var isCurrentOrFormerPartner = await (
                from selfMember in _dbContext.CoupleMembers.AsNoTracking()
                join targetMember in _dbContext.CoupleMembers.AsNoTracking()
                    on selfMember.CoupleId equals targetMember.CoupleId
                where selfMember.UserId == reporterUserId
                    && targetMember.UserId == targetId
                select selfMember.CoupleId)
                .AnyAsync(cancellationToken);

            var hasRelationship = isCurrentOrFormerPartner || await _dbContext.CoupleInvitations
                .AsNoTracking()
                .AnyAsync(
                    ci => (ci.SenderUserId == reporterUserId && ci.ReceiverUserId == targetId)
                        || (ci.SenderUserId == targetId && ci.ReceiverUserId == reporterUserId),
                    cancellationToken);

            if (!hasRelationship)
            {
                return (false, null);
            }

            var targetUser = await (
                from u in _dbContext.Users.AsNoTracking()
                join p in _dbContext.UserProfiles.AsNoTracking() on u.Id equals p.UserId into pj
                from profile in pj.DefaultIfEmpty()
                where u.Id == targetId && !u.IsDeleted && u.Status != UserStatus.Deleted
                select new { u.Id, DisplayName = profile != null ? profile.DisplayName : u.UserName })
                .FirstOrDefaultAsync(cancellationToken);

            return targetUser is null ? (false, null) : (true, targetUser.DisplayName);
        }

        return (true, "Báo cáo chung");
    }

    private async Task<Dictionary<(ReportTargetType, Guid), string>> LoadTargetSummariesAsync(
        IReadOnlyCollection<(ReportTargetType TargetType, Guid TargetId)> targets,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<(ReportTargetType, Guid), string>();
        if (targets.Count == 0) return result;

        var memoryIds = targets.Where(t => t.TargetType == ReportTargetType.Memory).Select(t => t.TargetId).Distinct().ToArray();
        if (memoryIds.Length > 0)
        {
            var memories = await _dbContext.Memories
                .AsNoTracking()
                .Where(m => memoryIds.Contains(m.Id))
                .Select(m => new { m.Id, m.Title })
                .ToListAsync(cancellationToken);
            foreach (var m in memories) result[(ReportTargetType.Memory, m.Id)] = m.Title;
        }

        var diaryIds = targets.Where(t => t.TargetType == ReportTargetType.Diary).Select(t => t.TargetId).Distinct().ToArray();
        if (diaryIds.Length > 0)
        {
            var diaries = await (
                from dn in _dbContext.DatePlanDiaryNotes.AsNoTracking()
                join dp in _dbContext.DatePlans.AsNoTracking() on dn.DatePlanId equals dp.Id
                where diaryIds.Contains(dn.Id)
                select new { dn.Id, dp.Title })
                .ToListAsync(cancellationToken);
            foreach (var d in diaries) result[(ReportTargetType.Diary, d.Id)] = $"Nhật ký — {d.Title}";
        }

        var userIds = targets.Where(t => t.TargetType == ReportTargetType.User).Select(t => t.TargetId).Distinct().ToArray();
        if (userIds.Length > 0)
        {
            var users = await LoadUserSummariesAsync(userIds, cancellationToken);
            foreach (var kv in users) result[(ReportTargetType.User, kv.Key)] = kv.Value.DisplayName;
        }

        return result;
    }

    private async Task<Dictionary<Guid, UserSummary>> LoadUserSummariesAsync(
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken)
    {
        if (userIds.Count == 0) return new Dictionary<Guid, UserSummary>();

        return await (
            from u in _dbContext.Users.AsNoTracking()
            join p in _dbContext.UserProfiles.AsNoTracking() on u.Id equals p.UserId into pj
            from profile in pj.DefaultIfEmpty()
            where userIds.Contains(u.Id)
            select new UserSummary(u.Id, profile != null ? profile.DisplayName : u.UserName, u.Email))
            .ToDictionaryAsync(x => x.UserId, cancellationToken);
    }

    private async Task<bool> IsEligibleReportManagerAsync(Guid userId, CancellationToken cancellationToken)
    {
        return await (
            from u in _dbContext.Users.AsNoTracking()
            join ur in _dbContext.UserRoles.AsNoTracking() on u.Id equals ur.UserId
            join rp in _dbContext.RolePermissions.AsNoTracking() on ur.RoleId equals rp.RoleId
            join p in _dbContext.Permissions.AsNoTracking() on rp.PermissionId equals p.Id
            where u.Id == userId
                && !u.IsDeleted
                && u.Status == UserStatus.Active
                && p.Code == AuthPolicies.CanManageReports
            select u.Id)
            .AnyAsync(cancellationToken);
    }

    private static bool IsValidStatusTransition(ReportStatus current, ReportStatus next)
    {
        if (current == next) return true;
        return (current, next) switch
        {
            (ReportStatus.Pending, ReportStatus.Reviewing or ReportStatus.Resolved or ReportStatus.Rejected) => true,
            (ReportStatus.Reviewing, ReportStatus.Pending or ReportStatus.Resolved or ReportStatus.Rejected) => true,
            (ReportStatus.Resolved or ReportStatus.Rejected, ReportStatus.Reviewing) => true,
            _ => false
        };
    }

    private static bool TryParseTargetType(string? raw, out ReportTargetType targetType)
    {
        targetType = default;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        return Enum.TryParse(raw.Trim(), ignoreCase: true, out targetType) && Enum.IsDefined(targetType);
    }

    private static bool TryParseStatus(string? raw, out ReportStatus status)
    {
        status = default;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        return Enum.TryParse(raw.Trim(), ignoreCase: true, out status) && Enum.IsDefined(status);
    }

    private static bool TryParseRowVersion(string? raw, out byte[]? bytes)
    {
        bytes = null;
        if (string.IsNullOrWhiteSpace(raw)) return true;
        try
        {
            bytes = Convert.FromBase64String(raw.Trim());
            return bytes.Length == 8;
        }
        catch
        {
            return false;
        }
    }

    private sealed record UserSummary(Guid UserId, string DisplayName, string Email);
}
