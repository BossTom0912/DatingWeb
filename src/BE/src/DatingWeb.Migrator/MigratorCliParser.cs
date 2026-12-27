namespace DatingWeb.Migrator;

public static class MigratorCliParser
{
    public const string ConnectionStringEnvVar = "ConnectionStrings__DefaultConnection";
    public const string ScriptsPathEnvVar = "MIGRATOR_SCRIPTS_PATH";

    public static string UsageText =>
        """
        Usage: DatingWeb.Migrator --mode <check|apply> [options]

        Options:
          --mode <check|apply>          Required. Execution mode.
          --scripts-path <path>         Optional. Path to docs/DB folder (or MIGRATOR_SCRIPTS_PATH env var).
          --connection-string <cs>      Optional. SQL Server connection string (ConnectionStrings__DefaultConnection env var takes precedence).
          --create-db-if-missing        Optional. Create target database if missing in apply mode (default: false).
          --fail-on-pending             Optional. Exit with code 2 in check mode when pending scripts remain.
          -h, --help                    Show this help text.

        Exit codes:
          0  Success (no pending scripts when --fail-on-pending is set)
          1  Invalid arguments or migration failure
          2  Pending scripts detected in check mode with --fail-on-pending
        """;

    public static MigratorCliParseResult Parse(
        string[] args,
        Func<string, string?>? environmentVariableGetter = null,
        string? baseDirectory = null,
        string? currentDirectory = null)
    {
        environmentVariableGetter ??= Environment.GetEnvironmentVariable;
        baseDirectory ??= AppContext.BaseDirectory;
        currentDirectory ??= Directory.GetCurrentDirectory();

        string? modeValue = null;
        string? scriptsPathArg = null;
        string? connectionStringArg = null;
        var createDatabaseIfMissing = false;
        var failOnPending = false;

        for (var i = 0; i < args.Length; i++)
        {
            var rawArg = args[i];
            if (string.IsNullOrEmpty(rawArg))
            {
                return MigratorCliParseResult.Failure("Encountered empty command-line argument.");
            }

            if (rawArg is "-h" or "--help")
            {
                return MigratorCliParseResult.Success(new MigratorCliOptions(
                    Mode: MigratorMode.Check,
                    ScriptsPath: string.Empty,
                    ConnectionString: string.Empty,
                    CreateDatabaseIfMissing: false,
                    FailOnPending: false,
                    ShowHelp: true));
            }

            var (optionName, inlineValue, hasInlineValue) = SplitOption(rawArg);

            switch (optionName.ToLowerInvariant())
            {
                case "--mode":
                    if (!TryReadValue(args, ref i, optionName, inlineValue, hasInlineValue, out var parsedMode, out var modeError))
                    {
                        return MigratorCliParseResult.Failure(modeError!);
                    }

                    modeValue = parsedMode;
                    break;

                case "--scripts-path":
                    if (!TryReadValue(args, ref i, optionName, inlineValue, hasInlineValue, out var parsedScriptsPath, out var scriptsError))
                    {
                        return MigratorCliParseResult.Failure(scriptsError!);
                    }

                    scriptsPathArg = parsedScriptsPath;
                    break;

                case "--connection-string":
                    if (!TryReadValue(args, ref i, optionName, inlineValue, hasInlineValue, out var parsedConnectionString, out var csError))
                    {
                        return MigratorCliParseResult.Failure(csError!);
                    }

                    connectionStringArg = parsedConnectionString;
                    break;

                case "--create-db-if-missing":
                    if (hasInlineValue)
                    {
                        return MigratorCliParseResult.Failure($"Option '{optionName}' does not accept a value.");
                    }

                    createDatabaseIfMissing = true;
                    break;

                case "--fail-on-pending":
                    if (hasInlineValue)
                    {
                        return MigratorCliParseResult.Failure($"Option '{optionName}' does not accept a value.");
                    }

                    failOnPending = true;
                    break;

                default:
                    return MigratorCliParseResult.Failure($"Unknown option '{optionName}'.");
            }
        }

        if (string.IsNullOrWhiteSpace(modeValue))
        {
            return MigratorCliParseResult.Failure("Option '--mode' is required and must be 'check' or 'apply'.");
        }

        MigratorMode mode;
        if (string.Equals(modeValue, "check", StringComparison.OrdinalIgnoreCase))
        {
            mode = MigratorMode.Check;
        }
        else if (string.Equals(modeValue, "apply", StringComparison.OrdinalIgnoreCase))
        {
            mode = MigratorMode.Apply;
        }
        else
        {
            return MigratorCliParseResult.Failure($"Invalid value '{modeValue}' for '--mode'. Expected 'check' or 'apply'.");
        }

        var envConnectionString = environmentVariableGetter(ConnectionStringEnvVar);
        var resolvedConnectionString = !string.IsNullOrWhiteSpace(envConnectionString)
            ? envConnectionString
            : connectionStringArg;

        if (string.IsNullOrWhiteSpace(resolvedConnectionString))
        {
            return MigratorCliParseResult.Failure(
                $"Connection string is required. Set '{ConnectionStringEnvVar}' or pass '--connection-string'.");
        }

        var envScriptsPath = environmentVariableGetter(ScriptsPathEnvVar);
        var resolvedScriptsPath = !string.IsNullOrWhiteSpace(scriptsPathArg)
            ? scriptsPathArg
            : !string.IsNullOrWhiteSpace(envScriptsPath)
                ? envScriptsPath
                : ResolveDefaultScriptsPath(baseDirectory, currentDirectory);

        return MigratorCliParseResult.Success(new MigratorCliOptions(
            Mode: mode,
            ScriptsPath: resolvedScriptsPath,
            ConnectionString: resolvedConnectionString,
            CreateDatabaseIfMissing: createDatabaseIfMissing,
            FailOnPending: failOnPending,
            ShowHelp: false));
    }

    public static string ResolveDefaultScriptsPath(string baseDirectory, string currentDirectory)
    {
        var candidateBase = Path.Combine(baseDirectory, "docs", "DB");
        if (Directory.Exists(candidateBase))
        {
            return candidateBase;
        }

        var candidateCurrent = Path.Combine(currentDirectory, "docs", "DB");
        if (Directory.Exists(candidateCurrent))
        {
            return candidateCurrent;
        }

        var fromCurrent = SearchAncestorsForDocsDb(currentDirectory);
        if (fromCurrent is not null)
        {
            return fromCurrent;
        }

        var fromBase = SearchAncestorsForDocsDb(baseDirectory);
        if (fromBase is not null)
        {
            return fromBase;
        }

        return candidateBase;
    }

    private static string? SearchAncestorsForDocsDb(string startDirectory)
    {
        if (string.IsNullOrWhiteSpace(startDirectory))
        {
            return null;
        }

        var dir = new DirectoryInfo(startDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "docs", "DB");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        return null;
    }

    private static (string Name, string? Value, bool HasValue) SplitOption(string arg)
    {
        var eqIndex = arg.IndexOf('=');
        if (eqIndex < 0)
        {
            return (arg, null, false);
        }

        return (arg[..eqIndex], arg[(eqIndex + 1)..], true);
    }

    private static bool TryReadValue(
        string[] args,
        ref int index,
        string optionName,
        string? inlineValue,
        bool hasInlineValue,
        out string? value,
        out string? error)
    {
        if (hasInlineValue)
        {
            if (string.IsNullOrWhiteSpace(inlineValue))
            {
                value = null;
                error = $"Option '{optionName}' requires a non-empty value.";
                return false;
            }

            value = inlineValue;
            error = null;
            return true;
        }

        if (index + 1 >= args.Length || string.IsNullOrWhiteSpace(args[index + 1]))
        {
            value = null;
            error = $"Option '{optionName}' requires a value.";
            return false;
        }

        index++;
        value = args[index];
        error = null;
        return true;
    }
}
