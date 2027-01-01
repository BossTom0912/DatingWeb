using Microsoft.Extensions.Options;

namespace DatingWeb.Api.Options;

public static class RateLimitingPolicies
{
    public const string AuthLogin = "auth-login";
    public const string AuthOtp = "auth-otp";
    public const string AuraLookup = "aura-lookup";
    public const string FileUpload = "file-upload";
    public const string CoupleInvitations = "couple-invitations";
}

public sealed class RateLimitPolicyRuleOptions
{
    public int PermitLimit { get; set; }
    public int WindowSeconds { get; set; }
}

public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    public bool Enabled { get; set; } = true;

    public RateLimitPolicyRuleOptions AuthLogin { get; set; } = new()
    {
        PermitLimit = 10,
        WindowSeconds = 60
    };

    public RateLimitPolicyRuleOptions AuthOtp { get; set; } = new()
    {
        PermitLimit = 5,
        WindowSeconds = 60
    };

    public RateLimitPolicyRuleOptions AuraLookup { get; set; } = new()
    {
        PermitLimit = 15,
        WindowSeconds = 60
    };

    public RateLimitPolicyRuleOptions FileUpload { get; set; } = new()
    {
        PermitLimit = 20,
        WindowSeconds = 60
    };

    public RateLimitPolicyRuleOptions CoupleInvitations { get; set; } = new()
    {
        PermitLimit = 10,
        WindowSeconds = 3600
    };
}

public sealed class RateLimitingOptionsValidator : IValidateOptions<RateLimitingOptions>
{
    public ValidateOptionsResult Validate(string? name, RateLimitingOptions options)
    {
        var failures = new List<string>();

        ValidatePolicy("AuthLogin", options.AuthLogin, failures);
        ValidatePolicy("AuthOtp", options.AuthOtp, failures);
        ValidatePolicy("AuraLookup", options.AuraLookup, failures);
        ValidatePolicy("FileUpload", options.FileUpload, failures);
        ValidatePolicy("CoupleInvitations", options.CoupleInvitations, failures);

        return failures.Count > 0
            ? ValidateOptionsResult.Fail(failures)
            : ValidateOptionsResult.Success;
    }

    private static void ValidatePolicy(
        string policyPropertyName,
        RateLimitPolicyRuleOptions? policy,
        List<string> failures)
    {
        if (policy is null)
        {
            failures.Add($"RateLimiting:{policyPropertyName} must be configured.");
            return;
        }

        if (policy.PermitLimit <= 0)
        {
            failures.Add($"RateLimiting:{policyPropertyName}:PermitLimit must be positive.");
        }

        if (policy.WindowSeconds <= 0)
        {
            failures.Add($"RateLimiting:{policyPropertyName}:WindowSeconds must be positive.");
        }
    }
}
