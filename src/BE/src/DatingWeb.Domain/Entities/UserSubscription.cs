using DatingWeb.Domain.Common;
using DatingWeb.Domain.Enums;

namespace DatingWeb.Domain.Entities;

public sealed class UserSubscription : Entity
{
    public Guid UserId { get; private set; }
    public Guid PlanId { get; private set; }
    public UserSubscriptionStatus Status { get; private set; }
    public DateTime StartedAt { get; private set; }
    public DateTime? ExpiresAt { get; private set; }
    public DateTime CreatedAt { get; private set; }
}
