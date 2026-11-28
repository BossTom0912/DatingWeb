using System.Text.Json;
using DatingWeb.Application.Common;
using DatingWeb.Application.Notifications;
using DatingWeb.Contracts.Common;
using DatingWeb.Contracts.Notifications;
using DatingWeb.Domain.Entities;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DatingWeb.Infrastructure.Notifications;

public sealed class NotificationService : INotificationService
{
    private readonly DatingWebDbContext _dbContext;
    private readonly IAuditWriter _auditWriter;
    private readonly IDbExceptionMapper _dbExceptionMapper;
    private readonly PagingOptions _pagingOptions;
    private readonly TimeProvider _timeProvider;

    public NotificationService(
        DatingWebDbContext dbContext,
        IAuditWriter auditWriter,
        IDbExceptionMapper dbExceptionMapper,
        PagingOptions pagingOptions,
        TimeProvider timeProvider)
    {
        _dbContext = dbContext;
        _auditWriter = auditWriter;
        _dbExceptionMapper = dbExceptionMapper;
        _pagingOptions = pagingOptions;
        _timeProvider = timeProvider;
    }

    public async Task<ApplicationResult<PagedResult<NotificationResponse>>> ListAsync(
        Guid userId,
        NotificationQuery query,
        CancellationToken cancellationToken)
    {
        var pagingError = _pagingOptions.Validate(query.PageNumber, query.PageSize);
        if (pagingError is not null)
        {
            return ApplicationResult<PagedResult<NotificationResponse>>.Failure(
                ApplicationResultStatus.ValidationError,
                pagingError.Code,
                pagingError.Message,
                pagingError.Field);
        }

        IQueryable<Notification> baseQuery = _dbContext.Notifications
            .AsNoTracking()
            .Where(notification => notification.UserId == userId);

        if (query.IsRead.HasValue)
        {
            baseQuery = query.IsRead.Value
                ? baseQuery.Where(notification => notification.ReadAt != null)
                : baseQuery.Where(notification => notification.ReadAt == null);
        }

        var totalItems = await baseQuery.CountAsync(cancellationToken);

        var items = await baseQuery
            .OrderByDescending(notification => notification.CreatedAt)
            .ThenByDescending(notification => notification.Id)
            .Skip((query.PageNumber - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToArrayAsync(cancellationToken);

        var responses = items
            .Select(MapNotification)
            .ToArray();

        return ApplicationResult<PagedResult<NotificationResponse>>.Success(
            PagedResult<NotificationResponse>.Create(responses, query.PageNumber, query.PageSize, totalItems));
    }

    public async Task<ApplicationResult<NotificationResponse>> MarkAsReadAsync(
        Guid userId,
        Guid notificationId,
        CancellationToken cancellationToken)
    {
        var existing = await _dbContext.Notifications
            .FirstOrDefaultAsync(notification => notification.Id == notificationId, cancellationToken);

        if (existing is null)
        {
            return ApplicationResult<NotificationResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.NotificationNotFound,
                "Notification was not found.");
        }

        if (existing.UserId != userId)
        {
            return ApplicationResult<NotificationResponse>.Failure(
                ApplicationResultStatus.Forbidden,
                ErrorCodes.NotificationNotOwner,
                "Current user does not own this notification.");
        }

        if (existing.ReadAt.HasValue)
        {
            return ApplicationResult<NotificationResponse>.Success(MapNotification(existing));
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;

        if (_dbContext.Database.IsRelational())
        {
            await _dbContext.Notifications
                .Where(notification => notification.Id == notificationId
                    && notification.UserId == userId
                    && notification.ReadAt == null)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(notification => notification.ReadAt, now),
                    cancellationToken);

            var reloaded = await _dbContext.Notifications
                .AsNoTracking()
                .SingleAsync(notification => notification.Id == notificationId, cancellationToken);

            return ApplicationResult<NotificationResponse>.Success(MapNotification(reloaded));
        }

        existing.MarkAsRead(now);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return ApplicationResult<NotificationResponse>.Success(MapNotification(existing));
    }

    public async Task<ApplicationResult<MarkAllNotificationsReadResponse>> MarkAllAsReadAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        var snapshotNow = _timeProvider.GetUtcNow().UtcDateTime;

        if (_dbContext.Database.IsRelational())
        {
            var updatedCount = await _dbContext.Notifications
                .Where(notification => notification.UserId == userId
                    && notification.ReadAt == null
                    && notification.CreatedAt <= snapshotNow)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(notification => notification.ReadAt, snapshotNow),
                    cancellationToken);

            return ApplicationResult<MarkAllNotificationsReadResponse>.Success(
                new MarkAllNotificationsReadResponse(updatedCount));
        }

        var unreadNotifications = await _dbContext.Notifications
            .Where(notification => notification.UserId == userId
                && notification.ReadAt == null
                && notification.CreatedAt <= snapshotNow)
            .ToListAsync(cancellationToken);

        foreach (var notification in unreadNotifications)
        {
            notification.MarkAsRead(snapshotNow);
        }

        if (unreadNotifications.Count > 0)
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        return ApplicationResult<MarkAllNotificationsReadResponse>.Success(
            new MarkAllNotificationsReadResponse(unreadNotifications.Count));
    }

    public async Task<ApplicationResult<NotificationSettingsResponse>> GetSettingsAsync(
        Guid userId,
        CancellationToken cancellationToken)
    {
        var userExists = await _dbContext.Users
            .AsNoTracking()
            .AnyAsync(user => user.Id == userId && !user.IsDeleted, cancellationToken);

        if (!userExists)
        {
            return ApplicationResult<NotificationSettingsResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.UserNotFound,
                "User was not found.");
        }

        var setting = await _dbContext.NotificationSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.UserId == userId, cancellationToken);

        if (setting is null)
        {
            return ApplicationResult<NotificationSettingsResponse>.Success(
                new NotificationSettingsResponse(
                    EnableCoupleInvitations: true,
                    EnableCoupleDisconnection: true,
                    EnableAnniversaryReminder: true,
                    EnableDatePlanReminder: true,
                    EnablePiggyBankReminder: true,
                    ReminderTime: null,
                    UpdatedAt: null));
        }

        return ApplicationResult<NotificationSettingsResponse>.Success(MapSettings(setting));
    }

    public async Task<ApplicationResult<NotificationSettingsResponse>> UpdateSettingsAsync(
        Guid userId,
        UpdateNotificationSettingsRequest request,
        CancellationToken cancellationToken)
    {
        var validationError = ValidateSettingsRequest(request);
        if (validationError is not null)
        {
            return ApplicationResult<NotificationSettingsResponse>.Failure(
                ApplicationResultStatus.ValidationError,
                validationError.Code,
                validationError.Message,
                validationError.Field);
        }

        var userExists = await _dbContext.Users
            .AsNoTracking()
            .AnyAsync(user => user.Id == userId && !user.IsDeleted, cancellationToken);

        if (!userExists)
        {
            return ApplicationResult<NotificationSettingsResponse>.Failure(
                ApplicationResultStatus.NotFound,
                ErrorCodes.UserNotFound,
                "User was not found.");
        }

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var setting = await _dbContext.NotificationSettings
                .FirstOrDefaultAsync(item => item.UserId == userId, cancellationToken);

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var oldValueJson = setting is null ? null : SerializeSettingsAuditPayload(setting);

            if (setting is null)
            {
                setting = NotificationSetting.Create(userId);
                _dbContext.NotificationSettings.Add(setting);
            }

            setting.UpdateSettings(
                request.EnableCoupleInvitations!.Value,
                request.EnableCoupleDisconnection!.Value,
                request.EnableAnniversaryReminder!.Value,
                request.EnableDatePlanReminder!.Value,
                request.EnablePiggyBankReminder!.Value,
                request.ReminderTime,
                now);

            _auditWriter.Stage(
                actorUserId: userId,
                action: "NotificationSettings.Updated",
                entityName: "NotificationSetting",
                entityId: setting.Id,
                oldValueJson: oldValueJson,
                newValueJson: SerializeSettingsAuditPayload(setting));

            try
            {
                await _dbContext.SaveChangesAsync(cancellationToken);
                return ApplicationResult<NotificationSettingsResponse>.Success(MapSettings(setting));
            }
            catch (DbUpdateException ex) when (attempt == 0 && _dbExceptionMapper.GetStatusCode(ex) == ApplicationResultStatus.Conflict)
            {
                _dbContext.ChangeTracker.Clear();
            }
        }

        throw new InvalidOperationException("Failed to persist notification settings after retrying unique constraint conflict.");
    }

    private static ApplicationError? ValidateSettingsRequest(UpdateNotificationSettingsRequest? request)
    {
        if (request is null)
        {
            return new ApplicationError(ErrorCodes.ValidationRequired, "Request body is required.");
        }

        if (!request.EnableCoupleInvitations.HasValue)
        {
            return new ApplicationError(
                ErrorCodes.ValidationRequired,
                "EnableCoupleInvitations is required.",
                "enableCoupleInvitations");
        }

        if (!request.EnableCoupleDisconnection.HasValue)
        {
            return new ApplicationError(
                ErrorCodes.ValidationRequired,
                "EnableCoupleDisconnection is required.",
                "enableCoupleDisconnection");
        }

        if (!request.EnableAnniversaryReminder.HasValue)
        {
            return new ApplicationError(
                ErrorCodes.ValidationRequired,
                "EnableAnniversaryReminder is required.",
                "enableAnniversaryReminder");
        }

        if (!request.EnableDatePlanReminder.HasValue)
        {
            return new ApplicationError(
                ErrorCodes.ValidationRequired,
                "EnableDatePlanReminder is required.",
                "enableDatePlanReminder");
        }

        if (!request.EnablePiggyBankReminder.HasValue)
        {
            return new ApplicationError(
                ErrorCodes.ValidationRequired,
                "EnablePiggyBankReminder is required.",
                "enablePiggyBankReminder");
        }

        return null;
    }

    private static string SerializeSettingsAuditPayload(NotificationSetting setting)
    {
        return JsonSerializer.Serialize(new
        {
            setting.EnableCoupleInvitations,
            setting.EnableCoupleDisconnection,
            setting.EnableAnniversaryReminder,
            setting.EnableDatePlanReminder,
            setting.EnablePiggyBankReminder,
            ReminderTime = setting.ReminderTime?.ToString("HH:mm:ss")
        });
    }

    private static NotificationResponse MapNotification(Notification notification)
    {
        return new NotificationResponse(
            notification.Id,
            notification.Type,
            notification.Title,
            notification.Message,
            notification.DataJson,
            notification.EventId,
            notification.ReadAt.HasValue,
            notification.ReadAt.HasValue ? NormalizeUtc(notification.ReadAt.Value) : null,
            NormalizeUtc(notification.CreatedAt));
    }

    private static NotificationSettingsResponse MapSettings(NotificationSetting setting)
    {
        return new NotificationSettingsResponse(
            setting.EnableCoupleInvitations,
            setting.EnableCoupleDisconnection,
            setting.EnableAnniversaryReminder,
            setting.EnableDatePlanReminder,
            setting.EnablePiggyBankReminder,
            setting.ReminderTime,
            setting.UpdatedAt.HasValue ? NormalizeUtc(setting.UpdatedAt.Value) : null);
    }

    private static DateTime NormalizeUtc(DateTime value)
    {
        return value.Kind == DateTimeKind.Utc
            ? value
            : DateTime.SpecifyKind(value, DateTimeKind.Utc);
    }
}
