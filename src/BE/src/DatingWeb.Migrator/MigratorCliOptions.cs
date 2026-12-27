namespace DatingWeb.Migrator;

public enum MigratorMode
{
    Check,
    Apply
}

public static class MigratorExitCodes
{
    public const int Success = 0;
    public const int Error = 1;
    public const int PendingMigrations = 2;
}

public sealed record MigratorCliOptions(
    MigratorMode Mode,
    string ScriptsPath,
    string ConnectionString,
    bool CreateDatabaseIfMissing,
    bool FailOnPending,
    bool ShowHelp);

public sealed record MigratorCliParseResult(
    bool IsSuccess,
    MigratorCliOptions? Options,
    string? ErrorMessage)
{
    public static MigratorCliParseResult Success(MigratorCliOptions options) => new(true, options, null);
    public static MigratorCliParseResult Failure(string errorMessage) => new(false, null, errorMessage);
}
