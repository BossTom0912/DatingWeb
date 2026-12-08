using Microsoft.Extensions.Options;

namespace DatingWeb.Api.Options;

public sealed class DataProtectionOptions
{
    public const string SectionName = "DataProtection";

    public string KeysPath { get; set; } = "App_Data/DataProtectionKeys";
    public string ApplicationName { get; set; } = "DatingWeb";
}

public sealed class DataProtectionOptionsValidator : IValidateOptions<DataProtectionOptions>
{
    public ValidateOptionsResult Validate(string? name, DataProtectionOptions options)
    {
        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.KeysPath))
        {
            failures.Add("DataProtection:KeysPath must be configured.");
        }

        if (string.IsNullOrWhiteSpace(options.ApplicationName))
        {
            failures.Add("DataProtection:ApplicationName must be configured.");
        }

        return failures.Count > 0
            ? ValidateOptionsResult.Fail(failures)
            : ValidateOptionsResult.Success;
    }
}
