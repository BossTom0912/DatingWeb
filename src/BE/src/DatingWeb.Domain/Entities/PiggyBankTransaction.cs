using DatingWeb.Domain.Common;
using DatingWeb.Domain.Enums;

namespace DatingWeb.Domain.Entities;

public sealed class PiggyBankTransaction : Entity
{
    public Guid GoalId { get; private set; }
    public Guid UserId { get; private set; }
    public decimal Amount { get; private set; }
    public PiggyBankTransactionType Type { get; private set; }
    public string? Note { get; private set; }
    public DateTime TransactionDate { get; private set; }
    public DateTime CreatedAt { get; private set; }
}
