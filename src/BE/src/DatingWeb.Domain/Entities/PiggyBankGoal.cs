using DatingWeb.Domain.Common;
using DatingWeb.Domain.Enums;

namespace DatingWeb.Domain.Entities;

public sealed class PiggyBankGoal : Entity
{
    public const int MaxNameLength = 200;
    public const int CurrencyCodeLength = 3;
    public const decimal MaxMoneyAmount = 9999999999999999.99m;

    public Guid CoupleId { get; private set; }
    public Guid? DatePlanId { get; private set; }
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

    public static PiggyBankGoal Create(
        Guid coupleId,
        string name,
        decimal targetAmount,
        string currencyCode,
        DateOnly? targetDate,
        Guid createdByUserId,
        DateTime createdAtUtc,
        Guid? datePlanId = null)
    {
        var trimmedName = ValidateRequiredName(name);
        ValidatePositiveMoney(targetAmount, nameof(targetAmount));
        var normalizedCurrency = ValidateCurrencyCode(currencyCode);

        return new PiggyBankGoal
        {
            Id = Guid.NewGuid(),
            CoupleId = coupleId,
            DatePlanId = datePlanId,
            Name = trimmedName,
            TargetAmount = targetAmount,
            CurrentAmount = 0m,
            CurrencyCode = normalizedCurrency,
            TargetDate = targetDate,
            Status = PiggyBankGoalStatus.Active,
            CreatedByUserId = createdByUserId,
            CreatedAt = EnsureUtc(createdAtUtc),
            IsDeleted = false
        };
    }

    public void UpdateDetails(
        string name,
        decimal targetAmount,
        string currencyCode,
        DateOnly? targetDate,
        bool hasTransactions,
        DateTime updatedAtUtc,
        bool allowReopenCompletedGoal = false,
        bool allowTargetBelowCurrentAmount = false)
    {
        if (IsDeleted)
        {
            throw new InvalidOperationException("Cannot update a deleted piggy bank goal.");
        }

        if (Status == PiggyBankGoalStatus.Archived)
        {
            throw new InvalidOperationException("Archived goal cannot be modified.");
        }

        var trimmedName = ValidateRequiredName(name);
        ValidatePositiveMoney(targetAmount, nameof(targetAmount));
        var normalizedCurrency = ValidateCurrencyCode(currencyCode);

        if (hasTransactions && !string.Equals(CurrencyCode, normalizedCurrency, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Currency code cannot be changed after transactions exist.");
        }

        if (!allowTargetBelowCurrentAmount && targetAmount < CurrentAmount)
        {
            throw new InvalidOperationException("Target amount cannot be lower than current saved amount.");
        }

        Name = trimmedName;
        TargetAmount = targetAmount;
        CurrencyCode = normalizedCurrency;
        TargetDate = targetDate;
        UpdatedAt = EnsureUtc(updatedAtUtc);

        // Standalone goals preserve Completed status (D06); linked DatePlan goals can reopen when budget increases above CurrentAmount.
        if (Status == PiggyBankGoalStatus.Active && CurrentAmount >= TargetAmount)
        {
            Status = PiggyBankGoalStatus.Completed;
        }
        else if (allowReopenCompletedGoal && Status == PiggyBankGoalStatus.Completed && CurrentAmount < TargetAmount)
        {
            Status = PiggyBankGoalStatus.Active;
        }
    }

    public void Archive(DateTime updatedAtUtc)
    {
        if (IsDeleted)
        {
            throw new InvalidOperationException("Cannot archive a deleted piggy bank goal.");
        }

        if (Status == PiggyBankGoalStatus.Archived)
        {
            throw new InvalidOperationException("Goal is already archived.");
        }

        Status = PiggyBankGoalStatus.Archived;
        UpdatedAt = EnsureUtc(updatedAtUtc);
    }

    public void ApplyTransaction(
        decimal signedDelta,
        bool allowCompletedGoalTransaction,
        bool allowOverTargetContribution,
        DateTime updatedAtUtc)
    {
        if (IsDeleted)
        {
            throw new InvalidOperationException("Cannot transact against a deleted piggy bank goal.");
        }

        if (Status == PiggyBankGoalStatus.Archived)
        {
            throw new InvalidOperationException("Archived goal cannot receive transactions.");
        }

        if (Status == PiggyBankGoalStatus.Completed && !allowCompletedGoalTransaction)
        {
            throw new InvalidOperationException("Completed goal cannot receive transactions.");
        }

        var newBalance = CurrentAmount + signedDelta;
        if (newBalance < 0m)
        {
            throw new InvalidOperationException("Transaction would make goal balance negative.");
        }

        if (newBalance > MaxMoneyAmount)
        {
            throw new InvalidOperationException("Transaction would exceed maximum supported money amount.");
        }

        if (signedDelta > 0m && newBalance > TargetAmount && !allowOverTargetContribution)
        {
            throw new InvalidOperationException("Transaction would cause balance to exceed goal target amount.");
        }

        CurrentAmount = newBalance;
        UpdatedAt = EnsureUtc(updatedAtUtc);

        if (Status == PiggyBankGoalStatus.Active && signedDelta > 0m && newBalance >= TargetAmount)
        {
            Status = PiggyBankGoalStatus.Completed;
        }
    }

    /// <summary>
    /// Simulates SQL Server ROWVERSION generation when running against non-SQL providers (e.g. EF Core InMemory unit tests).
    /// Must NOT be called on SQL Server where ROWVERSION is database-generated.
    /// </summary>
    public void AdvanceRowVersionForNonSqlProvider()
    {
        RowVersion = Guid.NewGuid().ToByteArray()[..8];
    }

    private static string ValidateRequiredName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new InvalidOperationException("Goal name is required.");
        }

        var trimmed = name.Trim();
        if (trimmed.Length > MaxNameLength)
        {
            throw new InvalidOperationException($"Goal name cannot exceed {MaxNameLength} characters.");
        }

        return trimmed;
    }

    private static void ValidatePositiveMoney(decimal amount, string fieldName)
    {
        if (amount <= 0m || amount > MaxMoneyAmount || decimal.Round(amount, 2) != amount)
        {
            throw new InvalidOperationException($"{fieldName} must be a positive decimal with at most 2 decimal places.");
        }
    }

    private static string ValidateCurrencyCode(string currencyCode)
    {
        if (string.IsNullOrWhiteSpace(currencyCode))
        {
            throw new InvalidOperationException("CurrencyCode is required.");
        }

        var trimmed = currencyCode.Trim();
        if (trimmed.Length != CurrencyCodeLength || !trimmed.All(static c => c is >= 'A' and <= 'Z'))
        {
            throw new InvalidOperationException("CurrencyCode must be exactly 3 uppercase ASCII letters.");
        }

        return trimmed;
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
