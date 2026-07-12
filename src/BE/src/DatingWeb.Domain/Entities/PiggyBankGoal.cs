using DatingWeb.Domain.Common;
using DatingWeb.Domain.Enums;

namespace DatingWeb.Domain.Entities;

public sealed class PiggyBankGoal : Entity
{
    public Guid CoupleId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public decimal TargetAmount { get; private set; }
    public decimal CurrentAmount { get; private set; }
    public string CurrencyCode { get; private set; } = string.Empty;
    public DateOnly? TargetDate { get; private set; }
    public PiggyBankGoalStatus Status { get; private set; } = PiggyBankGoalStatus.Active;
    public Guid CreatedByUserId { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }
    public bool IsDeleted { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
}
