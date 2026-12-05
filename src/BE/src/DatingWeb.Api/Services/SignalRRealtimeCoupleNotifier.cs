using DatingWeb.Api.Hubs;
using DatingWeb.Application.Common;
using Microsoft.AspNetCore.SignalR;

namespace DatingWeb.Api.Services;

/// <summary>
/// SignalR implementation of <see cref="IRealtimeCoupleNotifier"/> targeting user-scoped hub groups.
/// </summary>
public sealed class SignalRRealtimeCoupleNotifier : IRealtimeCoupleNotifier
{
    private readonly IHubContext<CoupleSyncHub> _hubContext;
    private readonly ILogger<SignalRRealtimeCoupleNotifier> _logger;

    public SignalRRealtimeCoupleNotifier(
        IHubContext<CoupleSyncHub> hubContext,
        ILogger<SignalRRealtimeCoupleNotifier> logger)
    {
        _hubContext = hubContext;
        _logger = logger;
    }

    public async Task NotifyUsersAsync(
        IEnumerable<Guid> userIds,
        string eventType,
        object? payload = null,
        CancellationToken cancellationToken = default)
    {
        var distinctUsers = userIds
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToArray();

        if (distinctUsers.Length == 0 || string.IsNullOrWhiteSpace(eventType))
        {
            return;
        }

        var message = new
        {
            eventType,
            payload,
            sentAtUtc = DateTimeOffset.UtcNow
        };

        try
        {
            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var linkedCts = cancellationToken.CanBeCanceled
                ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token)
                : null;
            var pushToken = linkedCts?.Token ?? timeoutCts.Token;

            var groups = distinctUsers.Select(CoupleSyncHub.UserGroup).ToArray();
            await _hubContext.Clients
                .Groups(groups)
                .SendAsync(CoupleSyncHub.ClientEventMethod, message, pushToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // Real-time push is best-effort after DB commit; never fail the API request on socket/timeout errors.
            _logger.LogWarning(ex, "Failed to push SignalR event {EventType}.", eventType);
        }
    }
}
