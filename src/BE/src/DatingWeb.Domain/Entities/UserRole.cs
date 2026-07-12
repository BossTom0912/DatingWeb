namespace DatingWeb.Domain.Entities;

public sealed class UserRole
{
    public Guid UserId { get; private set; }
    public Guid RoleId { get; private set; }
    public DateTime AssignedAt { get; private set; }
    public Guid? AssignedByUserId { get; private set; }

    public static UserRole Create(Guid userId, Guid roleId, Guid? assignedByUserId, DateTime assignedAt)
    {
        return new UserRole
        {
            UserId = userId,
            RoleId = roleId,
            AssignedByUserId = assignedByUserId,
            AssignedAt = assignedAt
        };
    }
}
