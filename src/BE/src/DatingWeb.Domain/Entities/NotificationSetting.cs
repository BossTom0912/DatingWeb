using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class NotificationSetting : Entity
{
    public Guid UserId { get; private set; }
    public bool EnableCoupleInvitations { get; private set; } = true;
    public bool EnableCoupleDisconnection { get; private set; } = true;
    public bool EnableAnniversaryReminder { get; private set; } = true;
    public bool EnableDatePlanReminder { get; private set; } = true;
    public bool EnablePiggyBankReminder { get; private set; } = true;
    public TimeOnly? ReminderTime { get; private set; }
    public DateTime? UpdatedAt { get; private set; }

    public static NotificationSetting Create(Guid userId)
    {
        return new NotificationSetting
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            EnableCoupleInvitations = true,
            EnableCoupleDisconnection = true,
            EnableAnniversaryReminder = true,
            EnableDatePlanReminder = true,
            EnablePiggyBankReminder = true
        };
    }

    public void UpdateSettings(
        bool enableCoupleInvitations,
        bool enableCoupleDisconnection,
        bool enableAnniversaryReminder,
        bool enableDatePlanReminder,
        bool enablePiggyBankReminder,
        TimeOnly? reminderTime,
        DateTime updatedAt)
    {
        EnableCoupleInvitations = enableCoupleInvitations;
        EnableCoupleDisconnection = enableCoupleDisconnection;
        EnableAnniversaryReminder = enableAnniversaryReminder;
        EnableDatePlanReminder = enableDatePlanReminder;
        EnablePiggyBankReminder = enablePiggyBankReminder;
        ReminderTime = reminderTime;
        UpdatedAt = updatedAt;
    }
}
