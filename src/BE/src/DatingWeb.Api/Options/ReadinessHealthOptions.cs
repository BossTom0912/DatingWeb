using Microsoft.Extensions.Options;

namespace DatingWeb.Api.Options;

public sealed class ReadinessHealthOptions
{
    public const string SectionName = "ReadinessHealth";

    public int DatabaseTimeoutSeconds { get; set; } = 3;
}

public sealed class ReadinessHealthOptionsValidator : IValidateOptions<ReadinessHealthOptions>
{
    public ValidateOptionsResult Validate(string? name, ReadinessHealthOptions options)
    {
        if (options.DatabaseTimeoutSeconds is <= 0 or > 30)
        {
            return ValidateOptionsResult.Fail("ReadinessHealth:DatabaseTimeoutSeconds must be between 1 and 30 seconds.");
        }

        return ValidateOptionsResult.Success;
    }
}
