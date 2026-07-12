using DatingWeb.Domain.Common;

namespace DatingWeb.Domain.Entities;

public sealed class NotificationSetting : Entity
{
    public Guid UserId { get; private set; }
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
            EnableAnniversaryReminder = true,
            EnableDatePlanReminder = true,
            EnablePiggyBankReminder = true
        };
    }
}
