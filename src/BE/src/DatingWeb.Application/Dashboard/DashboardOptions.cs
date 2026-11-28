namespace DatingWeb.Application.Dashboard;

public sealed class DashboardOptions
{
    public const string SectionName = "Dashboard";

    public int UpcomingMilestoneWindowDays { get; set; } = 90;

    public int MaxUpcomingMilestones { get; set; } = 5;
}
