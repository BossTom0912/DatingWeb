using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class ReportNote : Entity
{
    public Guid ReportId { get; private set; }
    public Guid ManagerUserId { get; private set; }
    public string Note { get; private set; } = string.Empty;
    public DateTime CreatedAt { get; private set; }
}
