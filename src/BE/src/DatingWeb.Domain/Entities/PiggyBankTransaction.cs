using DatingWeb.Domain.Common;
using DatingWeb.Domain.Enums;

namespace DatingWeb.Domain.Entities;

public sealed class PiggyBankTransaction : Entity
{
    public const int MaxNoteLength = 500;

    public Guid GoalId { get; private set; }
    public Guid UserId { get; private set; }
    public decimal Amount { get; private set; }
    public PiggyBankTransactionType Type { get; private set; }
    public PiggyBankAdjustmentDirection? AdjustmentDirection { get; private set; }
    public string? Note { get; private set; }
    public DateTime TransactionDate { get; private set; }
    public DateTime CreatedAt { get; private set; }

    public static PiggyBankTransaction Create(
        Guid goalId,
        Guid userId,
        decimal amount,
        PiggyBankTransactionType type,
        PiggyBankAdjustmentDirection? adjustmentDirection,
        string? note,
        DateTime transactionDateUtc,
        DateTime createdAtUtc)
    {
        if (amount <= 0m || amount > PiggyBankGoal.MaxMoneyAmount || decimal.Round(amount, 2) != amount)
        {
            throw new InvalidOperationException("Transaction amount must be a positive decimal with at most 2 decimal places.");
        }

        var normalizedNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (normalizedNote is not null && normalizedNote.Length > MaxNoteLength)
        {
            throw new InvalidOperationException($"Transaction note cannot exceed {MaxNoteLength} characters.");
        }

        switch (type)
        {
            case PiggyBankTransactionType.Contribution:
            case PiggyBankTransactionType.Withdrawal:
                if (adjustmentDirection.HasValue)
                {
                    throw new InvalidOperationException("AdjustmentDirection is only permitted for Adjustment transactions.");
                }
                break;

            case PiggyBankTransactionType.Adjustment:
                if (!adjustmentDirection.HasValue || !Enum.IsDefined(adjustmentDirection.Value))
                {
                    throw new InvalidOperationException("Adjustment transaction requires a valid AdjustmentDirection.");
                }

                if (normalizedNote is null)
                {
                    throw new InvalidOperationException("Adjustment transaction requires a non-empty reason in Note.");
                }
                break;

            default:
                throw new InvalidOperationException($"Unsupported transaction type: {type}.");
        }

        return new PiggyBankTransaction
        {
            Id = Guid.NewGuid(),
            GoalId = goalId,
            UserId = userId,
            Amount = amount,
            Type = type,
            AdjustmentDirection = adjustmentDirection,
            Note = normalizedNote,
            TransactionDate = EnsureUtc(transactionDateUtc),
            CreatedAt = EnsureUtc(createdAtUtc)
        };
    }

    public decimal GetSignedDelta() => ComputeSignedDelta(Amount, Type, AdjustmentDirection);

    public static decimal ComputeSignedDelta(
        decimal amount,
        PiggyBankTransactionType type,
        PiggyBankAdjustmentDirection? adjustmentDirection)
    {
        if (amount <= 0m)
        {
            throw new InvalidOperationException("Transaction amount must be positive.");
        }

        return type switch
        {
            PiggyBankTransactionType.Contribution => amount,
            PiggyBankTransactionType.Withdrawal => -amount,
            PiggyBankTransactionType.Adjustment => adjustmentDirection switch
            {
                PiggyBankAdjustmentDirection.Increase => amount,
                PiggyBankAdjustmentDirection.Decrease => -amount,
                _ => throw new InvalidOperationException("Adjustment transaction requires AdjustmentDirection Increase or Decrease.")
            },
            _ => throw new InvalidOperationException($"Unsupported transaction type: {type}.")
        };
    }

    public static decimal ReconcileBalance(IEnumerable<PiggyBankTransaction> transactions)
    {
        decimal balance = 0m;
        foreach (var transaction in transactions)
        {
            balance += transaction.GetSignedDelta();
        }
        return balance;
    }

    private static DateTime EnsureUtc(DateTime value)
    {
        return value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };
    }
}
