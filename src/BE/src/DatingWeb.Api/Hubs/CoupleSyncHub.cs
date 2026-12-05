using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace DatingWeb.Api.Hubs;

/// <summary>
/// Authenticated SignalR hub that groups connections by authenticated user ID for couple state sync.
/// </summary>
[Authorize]
public sealed class CoupleSyncHub : Hub
{
    public const string HubRoute = "/hubs/couple-sync";
    public const string ClientEventMethod = "CoupleEvent";

    public static string UserGroup(Guid userId) => $"user:{userId:D}";

    public override async Task OnConnectedAsync()
    {
        var rawUserId = Context.User?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
            ?? Context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        if (!Guid.TryParse(rawUserId, out var userId))
        {
            Context.Abort();
            return;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(userId));
        await base.OnConnectedAsync();
    }
}
