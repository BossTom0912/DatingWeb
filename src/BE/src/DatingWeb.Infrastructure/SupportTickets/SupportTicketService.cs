using System.Text.Json;
using DatingWeb.Application.Common;
using DatingWeb.Application.Files;
using DatingWeb.Application.SupportTickets;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.SupportTickets;
using DatingWeb.Domain.Entities;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Common;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DatingWeb.Infrastructure.SupportTickets;

public sealed class SupportTicketService : ISupportTicketService
{
    private const byte SupportNotificationType = 10;

    private readonly DatingWebDbContext _dbContext;
    private readonly IFileStorageService _fileStorageService;
    private readonly PagingOptions _pagingOptions;
    private readonly TimeProvider _timeProvider;
    private readonly IAuditWriter _auditWriter;
    private readonly INotificationWriter _notificationWriter;
    private readonly IRealtimeCoupleNotifier? _realtimeNotifier;

    public SupportTicketService(
        DatingWebDbContext dbContext,
        IFileStorageService fileStorageService,
        PagingOptions pagingOptions,
        TimeProvider timeProvider,
        IAuditWriter auditWriter,
        INotificationWriter notificationWriter,
        IRealtimeCoupleNotifier? realtimeNotifier = null)
    {
        _dbContext = dbContext;
        _fileStorageService = fileStorageService;
        _pagingOptions = pagingOptions;
        _timeProvider = timeProvider;
        _auditWriter = auditWriter;
        _notificationWriter = notificationWriter;
        _realtimeNotifier = realtimeNotifier;
    }

    public async Task<ApplicationResult<SupportTicketDetailResponse>> CreateAsync(
        Guid userId,
        CreateSupportTicketRequest request,
        CancellationToken cancellationToken = default)
    {
        var subject = request.Subject?.Trim() ?? string.Empty;
        if (subject.Length == 0)
        {
            return ApplicationResult<SupportTicketDetailResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "Subject is required.",
                "subject");
        }

        if (subject.Length > SupportTicket.MaxSubjectLength)
        {
            return ApplicationResult<SupportTicketDetailResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationMaxLength,
                $"Subject cannot exceed {SupportTicket.MaxSubjectLength} characters.",
                "subject");
        }

        var message = request.Message?.Trim() ?? string.Empty;
        if (message.Length == 0)
        {
            return ApplicationResult<SupportTicketDetailResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "Message is required.",
                "message");
        }

        if (message.Length > SupportTicketMessage.MaxMessageLength)
        {
            return ApplicationResult<SupportTicketDetailResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationMaxLength,
                $"Message cannot exceed {SupportTicketMessage.MaxMessageLength} characters.",
                "message");
        }

        var priority = SupportTicketPriority.Normal;
        if (!string.IsNullOrWhiteSpace(request.Priority) && !TryParsePriority(request.Priority, out priority))
        {
            return ApplicationResult<SupportTicketDetailResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "Priority must be Low, Normal, or High.",
                "priority");
        }

        if (request.AttachmentFileId.HasValue)
        {
            try
            {
                await _fileStorageService.ValidateFileOwnershipAndPurposeAsync(
                    request.AttachmentFileId.Value,
                    FilePurpose.SupportAttachment,
                    userId,
                    cancellationToken);
            }
            catch (FileOperationException ex)
            {
                return ex.ToFailure<SupportTicketDetailResponse>();
            }
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var ticket = SupportTicket.Create(userId, subject, priority, now);
        if (!_dbContext.Database.IsSqlServer())
        {
            ticket.AdvanceRowVersionForNonSqlProvider();
        }

        var firstMessage = SupportTicketMessage.Create(ticket.Id, userId, message, request.AttachmentFileId, now);

        _dbContext.SupportTickets.Add(ticket);
        _dbContext.SupportTicketMessages.Add(firstMessage);

        if (request.AttachmentFileId.HasValue)
        {
            var file = await _dbContext.Files.FirstOrDefaultAsync(f => f.Id == request.AttachmentFileId.Value, cancellationToken);
            file?.MarkBound(null, firstMessage.Id);
        }

        _auditWriter.Stage(
            userId,
            "SupportTicket.Created",
            "SupportTicket",
            ticket.Id,
            null,
            JsonSerializer.Serialize(new
            {
                ticket.Subject,
                Priority = ticket.Priority.ToString(),
                HasAttachment = request.AttachmentFileId.HasValue
            }),
            eventId: Guid.NewGuid());

        await _dbContext.SaveChangesAsync(cancellationToken);

        var detail = await BuildDetailAsync(ticket, cancellationToken);
        return ApplicationResult<SupportTicketDetailResponse>.Success(detail, ApplicationResultStatus.Created);
    }

    public async Task<ApplicationResult<PagedResult<SupportTicketSummaryResponse>>> ListMyAsync(
        Guid userId,
        SupportTicketQuery query,
        CancellationToken cancellationToken = default)
    {
        var pagingError = _pagingOptions.Validate(query.PageNumber, query.PageSize);
        if (pagingError is not null)
        {
            return ApplicationResult<PagedResult<SupportTicketSummaryResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                pagingError.Code,
                pagingError.Message);
        }

        var baseQuery = _dbContext.SupportTickets
            .AsNoTracking()
            .Where(t => t.UserId == userId);

        var filterError = ApplyFilters(ref baseQuery, query, managerUserId: null, out var searchTerm);
        if (filterError is not null)
        {
            return ApplicationResult<PagedResult<SupportTicketSummaryResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                filterError.Code,
                filterError.Message,
                filterError.Field);
        }

        if (searchTerm is not null)
        {
            baseQuery = baseQuery.Where(t => t.Subject.Contains(searchTerm));
        }

        var totalItems = await baseQuery.CountAsync(cancellationToken);
        var rows = await baseQuery
            .OrderByDescending(t => t.LastRepliedAt ?? t.CreatedAt)
            .ThenByDescending(t => t.Id)
            .ToPagedListAsync(query.PageNumber, query.PageSize, totalItems, cancellationToken);

        var items = await MapSummariesAsync(rows, cancellationToken);
        return ApplicationResult<PagedResult<SupportTicketSummaryResponse>>.Success(
            PagedResult<SupportTicketSummaryResponse>.Create(items, query.PageNumber, query.PageSize, totalItems));
    }

    public async Task<ApplicationResult<SupportTicketDetailResponse>> GetMyByIdAsync(
        Guid userId,
        Guid ticketId,
        CancellationToken cancellationToken = default)
    {
        var ticket = await _dbContext.SupportTickets
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == ticketId && t.UserId == userId, cancellationToken);

        if (ticket is null)
        {
            return ApplicationResult<SupportTicketDetailResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.SupportTicketNotFound,
                "Support ticket was not found.");
        }

        var detail = await BuildDetailAsync(ticket, cancellationToken);
        return ApplicationResult<SupportTicketDetailResponse>.Success(detail);
    }

    public async Task<ApplicationResult<SupportTicketMessageResponse>> ReplyByUserAsync(
        Guid userId,
        Guid ticketId,
        ReplySupportTicketRequest request,
        CancellationToken cancellationToken = default)
    {
        var ticket = await _dbContext.SupportTickets
            .FirstOrDefaultAsync(t => t.Id == ticketId && t.UserId == userId, cancellationToken);

        if (ticket is null)
        {
            return ApplicationResult<SupportTicketMessageResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.SupportTicketNotFound,
                "Support ticket was not found.");
        }

        return await AddMessageCoreAsync(ticket, userId, isStaff: false, request, cancellationToken);
    }

    public async Task<ApplicationResult<SupportTicketDetailResponse>> CloseByUserAsync(
        Guid userId,
        Guid ticketId,
        CancellationToken cancellationToken = default)
    {
        var ticket = await _dbContext.SupportTickets
            .FirstOrDefaultAsync(t => t.Id == ticketId && t.UserId == userId, cancellationToken);

        if (ticket is null)
        {
            return ApplicationResult<SupportTicketDetailResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.SupportTicketNotFound,
                "Support ticket was not found.");
        }

        if (ticket.Status == SupportTicketStatus.Closed)
        {
            var alreadyClosed = await BuildDetailAsync(ticket, cancellationToken);
            return ApplicationResult<SupportTicketDetailResponse>.Success(alreadyClosed);
        }

        var oldStatus = ticket.Status.ToString();
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        ticket.Close(userId, now);

        if (!_dbContext.Database.IsSqlServer())
        {
            ticket.AdvanceRowVersionForNonSqlProvider();
        }

        _auditWriter.Stage(
            userId,
            "SupportTicket.ClosedByUser",
            "SupportTicket",
            ticket.Id,
            JsonSerializer.Serialize(new { Status = oldStatus }),
            JsonSerializer.Serialize(new { Status = ticket.Status.ToString() }),
            eventId: Guid.NewGuid());

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApplicationResult<SupportTicketDetailResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.SupportTicketConcurrencyConflict,
                "Support ticket was updated by another user. Please refresh and try again.");
        }

        var detail = await BuildDetailAsync(ticket, cancellationToken);
        return ApplicationResult<SupportTicketDetailResponse>.Success(detail);
    }

    public async Task<ApplicationResult<PagedResult<SupportTicketSummaryResponse>>> ListForManagerAsync(
        Guid managerUserId,
        SupportTicketQuery query,
        CancellationToken cancellationToken = default)
    {
        var pagingError = _pagingOptions.Validate(query.PageNumber, query.PageSize);
        if (pagingError is not null)
        {
            return ApplicationResult<PagedResult<SupportTicketSummaryResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                pagingError.Code,
                pagingError.Message);
        }

        var baseQuery = _dbContext.SupportTickets.AsNoTracking().AsQueryable();

        var filterError = ApplyFilters(ref baseQuery, query, managerUserId, out var searchTerm);
        if (filterError is not null)
        {
            return ApplicationResult<PagedResult<SupportTicketSummaryResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                filterError.Code,
                filterError.Message,
                filterError.Field);
        }

        if (searchTerm is not null)
        {
            var matchingUserIds = await (
                from u in _dbContext.Users.AsNoTracking()
                join p in _dbContext.UserProfiles.AsNoTracking() on u.Id equals p.UserId into pj
                from profile in pj.DefaultIfEmpty()
                where u.Email.Contains(searchTerm)
                    || u.UserName.Contains(searchTerm)
                    || (profile != null && profile.DisplayName.Contains(searchTerm))
                select u.Id)
                .Take(200)
                .ToListAsync(cancellationToken);

            baseQuery = baseQuery.Where(t =>
                t.Subject.Contains(searchTerm) || matchingUserIds.Contains(t.UserId));
        }

        var totalItems = await baseQuery.CountAsync(cancellationToken);
        var rows = await baseQuery
            .OrderBy(t => t.Status == SupportTicketStatus.Open ? 0 : t.Status == SupportTicketStatus.InProgress ? 1 : 2)
            .ThenByDescending(t => t.Priority)
            .ThenByDescending(t => t.LastRepliedAt ?? t.CreatedAt)
            .ThenByDescending(t => t.Id)
            .ToPagedListAsync(query.PageNumber, query.PageSize, totalItems, cancellationToken);

        var items = await MapSummariesAsync(rows, cancellationToken);
        return ApplicationResult<PagedResult<SupportTicketSummaryResponse>>.Success(
            PagedResult<SupportTicketSummaryResponse>.Create(items, query.PageNumber, query.PageSize, totalItems));
    }

    public async Task<ApplicationResult<SupportTicketDetailResponse>> GetDetailForManagerAsync(
        Guid managerUserId,
        Guid ticketId,
        CancellationToken cancellationToken = default)
    {
        var ticket = await _dbContext.SupportTickets
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == ticketId, cancellationToken);

        if (ticket is null)
        {
            return ApplicationResult<SupportTicketDetailResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.SupportTicketNotFound,
                "Support ticket was not found.");
        }

        var detail = await BuildDetailAsync(ticket, cancellationToken);
        return ApplicationResult<SupportTicketDetailResponse>.Success(detail);
    }

    public async Task<ApplicationResult<SupportTicketDetailResponse>> AssignAsync(
        Guid managerUserId,
        Guid ticketId,
        AssignSupportTicketRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!TryParseRowVersion(request.ExpectedRowVersion, out var expectedRowVersion))
        {
            return ApplicationResult<SupportTicketDetailResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "ExpectedRowVersion must be a valid base64 string.",
                "expectedRowVersion");
        }

        var ticket = await _dbContext.SupportTickets
            .FirstOrDefaultAsync(t => t.Id == ticketId, cancellationToken);

        if (ticket is null)
        {
            return ApplicationResult<SupportTicketDetailResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.SupportTicketNotFound,
                "Support ticket was not found.");
        }

        if (expectedRowVersion is not null && !ticket.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return ApplicationResult<SupportTicketDetailResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.SupportTicketConcurrencyConflict,
                "Support ticket was updated by another user. Please refresh and try again.");
        }

        if (request.AssignedManagerId.HasValue)
        {
            var eligible = await IsEligibleSupportManagerAsync(request.AssignedManagerId.Value, cancellationToken);
            if (!eligible)
            {
                return ApplicationResult<SupportTicketDetailResponse>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.UserInvalidStatus,
                    "Assigned manager must be an active user with support ticket management permission.",
                    "assignedManagerId");
            }
        }

        var oldSnapshot = JsonSerializer.Serialize(new { ticket.AssignedManagerId, Status = ticket.Status.ToString() });
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        ticket.AssignTo(request.AssignedManagerId, now);

        if (expectedRowVersion is not null)
        {
            _dbContext.Entry(ticket).Property(t => t.RowVersion).OriginalValue = expectedRowVersion;
        }

        if (!_dbContext.Database.IsSqlServer())
        {
            ticket.AdvanceRowVersionForNonSqlProvider();
        }

        _auditWriter.Stage(
            managerUserId,
            "SupportTicket.Assigned",
            "SupportTicket",
            ticket.Id,
            oldSnapshot,
            JsonSerializer.Serialize(new { ticket.AssignedManagerId, Status = ticket.Status.ToString() }),
            eventId: Guid.NewGuid());

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApplicationResult<SupportTicketDetailResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.SupportTicketConcurrencyConflict,
                "Support ticket was updated by another user. Please refresh and try again.");
        }

        var detail = await BuildDetailAsync(ticket, cancellationToken);
        return ApplicationResult<SupportTicketDetailResponse>.Success(detail);
    }

    public async Task<ApplicationResult<SupportTicketMessageResponse>> ReplyByManagerAsync(
        Guid managerUserId,
        Guid ticketId,
        ReplySupportTicketRequest request,
        CancellationToken cancellationToken = default)
    {
        var ticket = await _dbContext.SupportTickets
            .FirstOrDefaultAsync(t => t.Id == ticketId, cancellationToken);

        if (ticket is null)
        {
            return ApplicationResult<SupportTicketMessageResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.SupportTicketNotFound,
                "Support ticket was not found.");
        }

        return await AddMessageCoreAsync(ticket, managerUserId, isStaff: true, request, cancellationToken);
    }

    public async Task<ApplicationResult<SupportTicketDetailResponse>> UpdateByManagerAsync(
        Guid managerUserId,
        Guid ticketId,
        UpdateSupportTicketRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Status) && string.IsNullOrWhiteSpace(request.Priority))
        {
            return ApplicationResult<SupportTicketDetailResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "At least one of Status or Priority must be provided.");
        }

        SupportTicketStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(request.Status))
        {
            if (!TryParseStatus(request.Status, out var s))
            {
                return ApplicationResult<SupportTicketDetailResponse>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.ValidationInvalidFormat,
                    "Status must be Open, InProgress, Resolved, or Closed.",
                    "status");
            }
            parsedStatus = s;
        }

        SupportTicketPriority? parsedPriority = null;
        if (!string.IsNullOrWhiteSpace(request.Priority))
        {
            if (!TryParsePriority(request.Priority, out var p))
            {
                return ApplicationResult<SupportTicketDetailResponse>.Failure(
                    ApplicationResultStatus.ValidationError,
                    ErrorCodes.ValidationInvalidFormat,
                    "Priority must be Low, Normal, or High.",
                    "priority");
            }
            parsedPriority = p;
        }

        if (!TryParseRowVersion(request.ExpectedRowVersion, out var expectedRowVersion))
        {
            return ApplicationResult<SupportTicketDetailResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationInvalidFormat,
                "ExpectedRowVersion must be a valid base64 string.",
                "expectedRowVersion");
        }

        var ticket = await _dbContext.SupportTickets
            .FirstOrDefaultAsync(t => t.Id == ticketId, cancellationToken);

        if (ticket is null)
        {
            return ApplicationResult<SupportTicketDetailResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.SupportTicketNotFound,
                "Support ticket was not found.");
        }

        if (expectedRowVersion is not null && !ticket.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return ApplicationResult<SupportTicketDetailResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.SupportTicketConcurrencyConflict,
                "Support ticket was updated by another user. Please refresh and try again.");
        }

        if (parsedStatus.HasValue && ticket.Status == SupportTicketStatus.Closed && parsedStatus.Value != SupportTicketStatus.Closed)
        {
            return ApplicationResult<SupportTicketDetailResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.SupportTicketClosed,
                "Closed support tickets cannot be reopened.");
        }

        var oldSnapshot = JsonSerializer.Serialize(new
        {
            Status = ticket.Status.ToString(),
            Priority = ticket.Priority.ToString()
        });

        var statusChanged = parsedStatus.HasValue && parsedStatus.Value != ticket.Status;
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        ticket.UpdateStatusAndPriority(parsedStatus, parsedPriority, managerUserId, now);

        if (expectedRowVersion is not null)
        {
            _dbContext.Entry(ticket).Property(t => t.RowVersion).OriginalValue = expectedRowVersion;
        }

        if (!_dbContext.Database.IsSqlServer())
        {
            ticket.AdvanceRowVersionForNonSqlProvider();
        }

        var eventId = Guid.NewGuid();
        _auditWriter.Stage(
            managerUserId,
            "SupportTicket.Updated",
            "SupportTicket",
            ticket.Id,
            oldSnapshot,
            JsonSerializer.Serialize(new
            {
                Status = ticket.Status.ToString(),
                Priority = ticket.Priority.ToString()
            }),
            eventId: eventId);

        if (statusChanged && ticket.Status is SupportTicketStatus.Resolved or SupportTicketStatus.Closed)
        {
            var statusVi = ticket.Status == SupportTicketStatus.Resolved ? "đã được giải quyết" : "đã được đóng";
            _notificationWriter.StageSingle(
                ticket.UserId,
                SupportNotificationType,
                "Cập nhật yêu cầu hỗ trợ",
                $"Yêu cầu hỗ trợ \"{ticket.Subject}\" {statusVi}.",
                JsonSerializer.Serialize(new { ticketId = ticket.Id, status = ticket.Status.ToString() }),
                eventId);
        }

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApplicationResult<SupportTicketDetailResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.SupportTicketConcurrencyConflict,
                "Support ticket was updated by another user. Please refresh and try again.");
        }

        if (statusChanged)
        {
            await _realtimeNotifier.NotifyEventsAsync(
                [ticket.UserId],
                [RealtimeCoupleEvents.SupportTicketUpdated, RealtimeCoupleEvents.NotificationChanged],
                new { ticketId = ticket.Id, status = ticket.Status.ToString() },
                CancellationToken.None);
        }

        var detail = await BuildDetailAsync(ticket, cancellationToken);
        return ApplicationResult<SupportTicketDetailResponse>.Success(detail);
    }

    private async Task<ApplicationResult<SupportTicketMessageResponse>> AddMessageCoreAsync(
        SupportTicket ticket,
        Guid senderUserId,
        bool isStaff,
        ReplySupportTicketRequest request,
        CancellationToken cancellationToken)
    {
        if (ticket.Status == SupportTicketStatus.Closed)
        {
            return ApplicationResult<SupportTicketMessageResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.SupportTicketClosed,
                "Cannot reply to a closed support ticket.");
        }

        var text = request.Message?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return ApplicationResult<SupportTicketMessageResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationRequired,
                "Message is required.",
                "message");
        }

        if (text.Length > SupportTicketMessage.MaxMessageLength)
        {
            return ApplicationResult<SupportTicketMessageResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                ErrorCodes.ValidationMaxLength,
                $"Message cannot exceed {SupportTicketMessage.MaxMessageLength} characters.",
                "message");
        }

        if (request.AttachmentFileId.HasValue)
        {
            try
            {
                await _fileStorageService.ValidateFileOwnershipAndPurposeAsync(
                    request.AttachmentFileId.Value,
                    FilePurpose.SupportAttachment,
                    senderUserId,
                    cancellationToken);
            }
            catch (FileOperationException ex)
            {
                return ex.ToFailure<SupportTicketMessageResponse>();
            }
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var message = SupportTicketMessage.Create(ticket.Id, senderUserId, text, request.AttachmentFileId, now);
        ticket.RecordReply(now, isStaff);

        if (isStaff && !ticket.AssignedManagerId.HasValue)
        {
            ticket.AssignTo(senderUserId, now);
        }

        if (!_dbContext.Database.IsSqlServer())
        {
            ticket.AdvanceRowVersionForNonSqlProvider();
        }

        _dbContext.SupportTicketMessages.Add(message);

        if (request.AttachmentFileId.HasValue)
        {
            var file = await _dbContext.Files.FirstOrDefaultAsync(f => f.Id == request.AttachmentFileId.Value, cancellationToken);
            file?.MarkBound(null, message.Id);
        }

        var eventId = Guid.NewGuid();
        _auditWriter.Stage(
            senderUserId,
            isStaff ? "SupportTicket.ManagerReplied" : "SupportTicket.UserReplied",
            "SupportTicket",
            ticket.Id,
            null,
            JsonSerializer.Serialize(new
            {
                MessageId = message.Id,
                HasAttachment = request.AttachmentFileId.HasValue,
                Status = ticket.Status.ToString()
            }),
            eventId: eventId);

        Guid? notifyRecipient = null;
        if (isStaff && ticket.UserId != senderUserId)
        {
            notifyRecipient = ticket.UserId;
            _notificationWriter.StageSingle(
                ticket.UserId,
                SupportNotificationType,
                "Phản hồi từ đội ngũ hỗ trợ",
                $"Yêu cầu \"{ticket.Subject}\" vừa có phản hồi mới.",
                JsonSerializer.Serialize(new { ticketId = ticket.Id, messageId = message.Id }),
                eventId);
        }
        else if (!isStaff && ticket.AssignedManagerId.HasValue && ticket.AssignedManagerId.Value != senderUserId)
        {
            notifyRecipient = ticket.AssignedManagerId.Value;
            _notificationWriter.StageSingle(
                ticket.AssignedManagerId.Value,
                SupportNotificationType,
                "Người dùng đã phản hồi ticket",
                $"Ticket \"{ticket.Subject}\" vừa có tin nhắn mới từ người dùng.",
                JsonSerializer.Serialize(new { ticketId = ticket.Id, messageId = message.Id }),
                eventId);
        }

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ApplicationResult<SupportTicketMessageResponse>.Failure(
                ApplicationResultStatus.Conflict,
                ErrorCodes.SupportTicketConcurrencyConflict,
                "Support ticket was updated by another user. Please refresh and try again.");
        }

        if (notifyRecipient.HasValue)
        {
            await _realtimeNotifier.NotifyEventsAsync(
                [notifyRecipient.Value],
                [RealtimeCoupleEvents.SupportTicketUpdated, RealtimeCoupleEvents.NotificationChanged],
                new { ticketId = ticket.Id, messageId = message.Id },
                CancellationToken.None);
        }

        var users = await LoadUserSummariesAsync([senderUserId], cancellationToken);
        var senderName = users.TryGetValue(senderUserId, out var u) ? u.DisplayName : "User";

        return ApplicationResult<SupportTicketMessageResponse>.Success(
            new SupportTicketMessageResponse(
                message.Id,
                message.TicketId,
                message.SenderUserId,
                senderName,
                isStaff,
                message.Message,
                message.AttachmentFileId,
                message.AttachmentFileId.HasValue ? $"/api/files/{message.AttachmentFileId.Value}/content" : null,
                UtcDateTimeHelper.NormalizeUtc(message.CreatedAt)),
            ApplicationResultStatus.Created);
    }

    public async Task<IReadOnlyList<SupportTicketSummaryResponse>> MapSummariesAsync(
        IReadOnlyList<SupportTicket> tickets,
        CancellationToken cancellationToken = default)
    {
        if (tickets.Count == 0) return Array.Empty<SupportTicketSummaryResponse>();

        var ticketIds = tickets.Select(t => t.Id).ToArray();
        var counts = await _dbContext.SupportTicketMessages
            .AsNoTracking()
            .Where(m => ticketIds.Contains(m.TicketId))
            .GroupBy(m => m.TicketId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);

        var userIds = tickets
            .SelectMany(t => t.AssignedManagerId.HasValue
                ? new[] { t.UserId, t.AssignedManagerId.Value }
                : new[] { t.UserId })
            .Distinct()
            .ToArray();

        var users = await LoadUserSummariesAsync(userIds, cancellationToken);

        return tickets.Select(t =>
        {
            users.TryGetValue(t.UserId, out var owner);
            UserSummary? manager = null;
            if (t.AssignedManagerId.HasValue) users.TryGetValue(t.AssignedManagerId.Value, out manager);
            counts.TryGetValue(t.Id, out var msgCount);

            return new SupportTicketSummaryResponse(
                t.Id,
                t.UserId,
                owner?.DisplayName ?? "Unknown",
                owner?.Email ?? string.Empty,
                t.Subject,
                t.Status.ToString(),
                t.Priority.ToString(),
                t.AssignedManagerId,
                manager?.DisplayName,
                msgCount,
                UtcDateTimeHelper.NormalizeUtc(t.LastRepliedAt),
                UtcDateTimeHelper.NormalizeUtc(t.CreatedAt),
                UtcDateTimeHelper.NormalizeUtc(t.UpdatedAt),
                UtcDateTimeHelper.NormalizeUtc(t.ResolvedAt),
                UtcDateTimeHelper.NormalizeUtc(t.ClosedAt),
                Convert.ToBase64String(t.RowVersion));
        }).ToArray();
    }

    private async Task<SupportTicketDetailResponse> BuildDetailAsync(
        SupportTicket ticket,
        CancellationToken cancellationToken)
    {
        var messages = await _dbContext.SupportTicketMessages
            .AsNoTracking()
            .Where(m => m.TicketId == ticket.Id)
            .OrderBy(m => m.CreatedAt)
            .ThenBy(m => m.Id)
            .ToListAsync(cancellationToken);

        var userIds = new HashSet<Guid> { ticket.UserId };
        if (ticket.AssignedManagerId.HasValue) userIds.Add(ticket.AssignedManagerId.Value);
        foreach (var m in messages) userIds.Add(m.SenderUserId);

        var users = await LoadUserSummariesAsync(userIds.ToArray(), cancellationToken);

        var staffSenderIds = await (
            from ur in _dbContext.UserRoles.AsNoTracking()
            join rp in _dbContext.RolePermissions.AsNoTracking() on ur.RoleId equals rp.RoleId
            join p in _dbContext.Permissions.AsNoTracking() on rp.PermissionId equals p.Id
            where userIds.Contains(ur.UserId) && p.Code == AuthPolicies.CanManageSupportTickets
            select ur.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);
        var staffSet = staffSenderIds.ToHashSet();

        users.TryGetValue(ticket.UserId, out var owner);
        UserSummary? manager = null;
        if (ticket.AssignedManagerId.HasValue) users.TryGetValue(ticket.AssignedManagerId.Value, out manager);

        var messageDtos = messages.Select(m =>
        {
            users.TryGetValue(m.SenderUserId, out var sender);
            var isStaff = m.SenderUserId != ticket.UserId && staffSet.Contains(m.SenderUserId);
            return new SupportTicketMessageResponse(
                m.Id,
                m.TicketId,
                m.SenderUserId,
                sender?.DisplayName ?? "Unknown",
                isStaff,
                m.Message,
                m.AttachmentFileId,
                m.AttachmentFileId.HasValue ? $"/api/files/{m.AttachmentFileId.Value}/content" : null,
                UtcDateTimeHelper.NormalizeUtc(m.CreatedAt));
        }).ToArray();

        return new SupportTicketDetailResponse(
            ticket.Id,
            ticket.UserId,
            owner?.DisplayName ?? "Unknown",
            owner?.Email ?? string.Empty,
            ticket.Subject,
            ticket.Status.ToString(),
            ticket.Priority.ToString(),
            ticket.AssignedManagerId,
            manager?.DisplayName,
            UtcDateTimeHelper.NormalizeUtc(ticket.LastRepliedAt),
            UtcDateTimeHelper.NormalizeUtc(ticket.CreatedAt),
            UtcDateTimeHelper.NormalizeUtc(ticket.UpdatedAt),
            UtcDateTimeHelper.NormalizeUtc(ticket.ResolvedAt),
            UtcDateTimeHelper.NormalizeUtc(ticket.ClosedAt),
            Convert.ToBase64String(ticket.RowVersion),
            messageDtos);
    }

    private static ApplicationError? ApplyFilters(
        ref IQueryable<SupportTicket> baseQuery,
        SupportTicketQuery query,
        Guid? managerUserId,
        out string? searchTerm)
    {
        searchTerm = string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim();

        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            if (!TryParseStatus(query.Status, out var status))
            {
                return new ApplicationError(
                    ErrorCodes.ValidationInvalidFormat,
                    "Status must be Open, InProgress, Resolved, or Closed.",
                    "status");
            }

            baseQuery = baseQuery.Where(t => t.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(query.Priority))
        {
            if (!TryParsePriority(query.Priority, out var priority))
            {
                return new ApplicationError(
                    ErrorCodes.ValidationInvalidFormat,
                    "Priority must be Low, Normal, or High.",
                    "priority");
            }

            baseQuery = baseQuery.Where(t => t.Priority == priority);
        }

        if (managerUserId.HasValue)
        {
            if (query.AssignedToMe)
            {
                baseQuery = baseQuery.Where(t => t.AssignedManagerId == managerUserId.Value);
            }
            else if (query.UnassignedOnly)
            {
                baseQuery = baseQuery.Where(t => t.AssignedManagerId == null);
            }
        }

        return null;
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

    private async Task<bool> IsEligibleSupportManagerAsync(Guid userId, CancellationToken cancellationToken)
    {
        return await (
            from u in _dbContext.Users.AsNoTracking()
            join ur in _dbContext.UserRoles.AsNoTracking() on u.Id equals ur.UserId
            join rp in _dbContext.RolePermissions.AsNoTracking() on ur.RoleId equals rp.RoleId
            join p in _dbContext.Permissions.AsNoTracking() on rp.PermissionId equals p.Id
            where u.Id == userId
                && !u.IsDeleted
                && u.Status == UserStatus.Active
                && p.Code == AuthPolicies.CanManageSupportTickets
            select u.Id)
            .AnyAsync(cancellationToken);
    }

    private static bool TryParseStatus(string? raw, out SupportTicketStatus status)
    {
        status = default;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        return Enum.TryParse(raw.Trim(), ignoreCase: true, out status) && Enum.IsDefined(status);
    }

    private static bool TryParsePriority(string? raw, out SupportTicketPriority priority)
    {
        priority = default;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        return Enum.TryParse(raw.Trim(), ignoreCase: true, out priority) && Enum.IsDefined(priority);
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
