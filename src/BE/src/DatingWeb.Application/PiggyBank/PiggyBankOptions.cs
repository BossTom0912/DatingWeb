namespace DatingWeb.Application.PiggyBank;

public sealed class PiggyBankOptions
{
    public const string SectionName = "PiggyBank";

    public bool AllowOverTargetContribution { get; set; } = false;

    public bool AllowCompletedGoalTransaction { get; set; } = false;
}
