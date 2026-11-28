namespace DatingWeb.Application.Couples;

public interface IDaysTogetherCalculator
{
    int CalculateDaysTogether(DateOnly relationshipStartDate, DateOnly referenceDateUtc);

    int CalculateDaysTogether(DateOnly relationshipStartDate, TimeProvider timeProvider);
}

public sealed class DaysTogetherCalculator : IDaysTogetherCalculator
{
    public static DaysTogetherCalculator Instance { get; } = new();

    public static int Calculate(DateOnly relationshipStartDate, DateOnly referenceDateUtc)
    {
        return Math.Max(1, referenceDateUtc.DayNumber - relationshipStartDate.DayNumber + 1);
    }

    public static int Calculate(DateOnly relationshipStartDate, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        var utcToday = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        return Calculate(relationshipStartDate, utcToday);
    }

    public int CalculateDaysTogether(DateOnly relationshipStartDate, DateOnly referenceDateUtc)
    {
        return Calculate(relationshipStartDate, referenceDateUtc);
    }

    public int CalculateDaysTogether(DateOnly relationshipStartDate, TimeProvider timeProvider)
    {
        return Calculate(relationshipStartDate, timeProvider);
    }
}
