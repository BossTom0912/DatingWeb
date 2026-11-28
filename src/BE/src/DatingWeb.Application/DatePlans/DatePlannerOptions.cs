namespace DatingWeb.Application.DatePlans;

public sealed class DatePlannerOptions
{
    public const string SectionName = "DatePlanner";

    public string TimeZoneId { get; set; } = "Asia/Ho_Chi_Minh";

    public bool TryResolveTimeZone(out TimeZoneInfo? timeZone)
    {
        if (string.IsNullOrWhiteSpace(TimeZoneId))
        {
            timeZone = null;
            return false;
        }

        try
        {
            timeZone = TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);
            return true;
        }
        catch (TimeZoneNotFoundException)
        {
            timeZone = null;
            return false;
        }
        catch (InvalidTimeZoneException)
        {
            timeZone = null;
            return false;
        }
    }

    public TimeZoneInfo ResolveTimeZone()
    {
        return TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);
    }
}
