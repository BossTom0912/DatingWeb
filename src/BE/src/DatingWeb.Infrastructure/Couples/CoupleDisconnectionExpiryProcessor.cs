using System.Data;
using DatingWeb.Application.Common;
using DatingWeb.Application.Couples;
using DatingWeb.Domain.Enums;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace DatingWeb.Infrastructure.Couples;

public sealed class CoupleDisconnectionExpiryProcessor : ICoupleDisconnectionExpiryProcessor
{
    private readonly DatingWebDbContext _dbContext;
    private readonly TimeProvider _timeProvider;
    private readonly INotificationWriter _notificationWriter;
    private readonly IAuditWriter _auditWriter;
    private readonly ITransactionLockHelper _transactionLockHelper;
    private readonly ILogger<CoupleDisconnectionExpiryProcessor> _logger;
    private readonly IRealtimeCoupleNotifier? _realtimeNotifier;

    public CoupleDisconnectionExpiryProcessor(
        DatingWebDbContext dbContext,
        TimeProvider timeProvider,
        INotificationWriter notificationWriter,
        IAuditWriter auditWriter,
        ITransactionLockHelper transactionLockHelper,
        ILogger<CoupleDisconnectionExpiryProcessor> logger,
        IRealtimeCoupleNotifier? realtimeNotifier = null)
    {
        _dbContext = dbContext;
        _timeProvider = timeProvider;
        _notificationWriter = notificationWriter;
        _auditWriter = auditWriter;
        _transactionLockHelper = transactionLockHelper;
        _logger = logger;
        _realtimeNotifier = realtimeNotifier;
    }

    public async Task<int> ProcessExpiredRequestsAsync(CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        // Query open requests in PendingPartnerApproval or PartnerRejected whose ExpiresAt <= now
        var expiredCandidateIds = await _dbContext.CoupleDisconnectionRequests
            .AsNoTracking()
            .Where(r => r.IsOpen
                && (r.Status == CoupleDisconnectionRequestStatus.PendingPartnerApproval
                    || r.Status == CoupleDisconnectionRequestStatus.PartnerRejected)
                && r.ExpiresAt.HasValue
                && r.ExpiresAt.Value <= now)
            .Select(r => new { r.Id, r.CoupleId })
            .ToListAsync(cancellationToken);

        if (expiredCandidateIds.Count == 0)
        {
            return 0;
        }

        var processedCount = 0;

        foreach (var candidate in expiredCandidateIds)
        {
            try
            {
                await using var transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

                // Lock couple row to serialize against competing mutations
                await _transactionLockHelper.AcquireCoupleLockAsync(candidate.CoupleId, cancellationToken);

                var request = await _dbContext.CoupleDisconnectionRequests
                    .FirstOrDefaultAsync(r => r.Id == candidate.Id, cancellationToken);

                if (request == null || !request.IsOpen)
                {
                    // Already processed or transitioned by another instance
                    await transaction.RollbackAsync(cancellationToken);
                    continue;
                }

                if (request.Status != CoupleDisconnectionRequestStatus.PendingPartnerApproval
                    && request.Status != CoupleDisconnectionRequestStatus.PartnerRejected)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    continue;
                }

                if (!request.ExpiresAt.HasValue || request.ExpiresAt.Value > now)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    continue;
                }

                request.Expire(now);

                // Find both members of the couple to notify
                var memberUserIds = await _dbContext.CoupleMembers
                    .Where(m => m.CoupleId == request.CoupleId)
                    .Select(m => m.UserId)
                    .Distinct()
                    .ToListAsync(cancellationToken);

                var eventId = Guid.NewGuid();
                var notificationItems = memberUserIds.Select(userId => new NotificationDispatchItem(
                    userId,
                    1,
                    "Couple cancellation request expired",
                    "The couple cancellation request has expired after 7 days without response or escalation.",
                    $"{{\"requestId\":\"{request.Id}\",\"coupleId\":\"{request.CoupleId}\"}}"
                )).ToList();

                await _notificationWriter.StageEventNotificationsAsync(
                    eventId,
                    "Disconnect.Expired",
                    notificationItems,
                    cancellationToken);

                _auditWriter.Stage(
                    null, // Background job actor
                    "Couple.DisconnectionRequest.Expired",
                    "CoupleDisconnectionRequest",
                    request.Id,
                    System.Text.Json.JsonSerializer.Serialize(new { Status = "Pending", IsOpen = true }),
                    System.Text.Json.JsonSerializer.Serialize(new { Status = "Expired", IsOpen = false }),
                    eventId);

                await _dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                processedCount++;

                if (_realtimeNotifier is not null && memberUserIds.Count > 0)
                {
                    await _realtimeNotifier.NotifyEventsAsync(
                        memberUserIds,
                        [RealtimeCoupleEvents.DisconnectionChanged, RealtimeCoupleEvents.NotificationChanged],
                        new { requestId = request.Id, coupleId = request.CoupleId, status = "Expired" },
                        CancellationToken.None);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to process expiration for request {RequestId}.", candidate.Id);
            }
            finally
            {
                _dbContext.ChangeTracker.Clear();
            }
        }

        return processedCount;
    }
}
