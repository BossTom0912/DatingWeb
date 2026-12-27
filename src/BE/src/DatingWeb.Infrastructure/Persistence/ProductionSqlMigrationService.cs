using System.Data;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace DatingWeb.Infrastructure.Persistence;

public sealed record MigrationCheckResult(
    string DatabaseName,
    bool DatabaseExists,
    bool SchemaVersionsTableExists,
    bool LegacySchemaWithoutVersionTable,
    IReadOnlyList<string> AppliedScripts,
    IReadOnlyList<string> PendingScripts)
{
    public bool HasPendingMigrations => PendingScripts.Count > 0;
}

public sealed record MigrationApplyResult(
    string DatabaseName,
    bool DatabaseCreated,
    IReadOnlyList<string> AlreadyAppliedScripts,
    IReadOnlyList<string> NewlyAppliedScripts);

public sealed class ProductionSqlMigrationService
{
    public const string AppLockResource = "DatingWeb_Production_SqlMigration";
    public const string AppLockMode = "Exclusive";
    public const string AppLockOwner = "Session";
    public const int DefaultAppLockTimeoutMs = 60_000;
    public const int DefaultCommandTimeoutSeconds = 120;

    private const string BaselineScriptName = "DB_DATINGWEB_V1.sql";

    private static readonly HashSet<string> SystemDatabases = new(StringComparer.OrdinalIgnoreCase)
    {
        "master",
        "model",
        "msdb",
        "tempdb"
    };

    private static readonly Regex ConnectionSecretRegex = new(
        @"(?i)\b(password|pwd|user\s*id|uid|access\s*token|accountkey|sharedaccesskey|clientsecret)\s*=\s*(?:""[^""]*""|'[^']*'|[^;\r\n]*)",
        RegexOptions.Compiled);

    private readonly Action<string>? _logger;
    private readonly int _lockTimeoutMs;
    private readonly int _commandTimeoutSeconds;

    public ProductionSqlMigrationService(
        Action<string>? logger = null,
        int lockTimeoutMs = DefaultAppLockTimeoutMs,
        int commandTimeoutSeconds = DefaultCommandTimeoutSeconds)
    {
        if (lockTimeoutMs < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(lockTimeoutMs), "Lock timeout must be non-negative.");
        }

        if (commandTimeoutSeconds <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(commandTimeoutSeconds), "Command timeout must be positive.");
        }

        _logger = logger;
        _lockTimeoutMs = lockTimeoutMs;
        _commandTimeoutSeconds = commandTimeoutSeconds;
    }

    public async Task<MigrationCheckResult> CheckAsync(
        string targetConnectionString,
        string scriptsRootPath,
        CancellationToken cancellationToken = default)
    {
        var databaseName = ParseAndValidateTargetDatabaseName(targetConnectionString);
        SqlMigrationRunner.PreflightScripts(scriptsRootPath, isFreshInit: true);

        var masterConnectionString = BuildMasterConnectionString(targetConnectionString);
        var databaseExists = await DatabaseExistsAsync(masterConnectionString, databaseName, cancellationToken);

        if (!databaseExists)
        {
            var allScripts = SqlMigrationRunner.DiscoverScriptsInOrder(scriptsRootPath, isFreshInit: true)
                .Select(s => s.ScriptName)
                .ToList();

            return new MigrationCheckResult(
                DatabaseName: databaseName,
                DatabaseExists: false,
                SchemaVersionsTableExists: false,
                LegacySchemaWithoutVersionTable: false,
                AppliedScripts: Array.Empty<string>(),
                PendingScripts: allScripts);
        }

        await using var conn = new SqlConnection(targetConnectionString);
        await conn.OpenAsync(cancellationToken);

        var schemaVersionsExists = await TableExistsAsync(conn, "app", "SchemaVersions", transaction: null, cancellationToken);
        var hasUsersTable = await TableExistsAsync(conn, "app", "Users", transaction: null, cancellationToken);

        if (!schemaVersionsExists)
        {
            var isFreshInit = !hasUsersTable;
            var pending = SqlMigrationRunner.DiscoverScriptsInOrder(scriptsRootPath, isFreshInit)
                .Select(s => s.ScriptName)
                .ToList();

            return new MigrationCheckResult(
                DatabaseName: databaseName,
                DatabaseExists: true,
                SchemaVersionsTableExists: false,
                LegacySchemaWithoutVersionTable: hasUsersTable,
                AppliedScripts: Array.Empty<string>(),
                PendingScripts: pending);
        }

        var appliedSet = await SqlMigrationRunner.GetAppliedScriptsAsync(conn, cancellationToken);
        var includeBaseline = appliedSet.Contains(BaselineScriptName) || !hasUsersTable;
        var discoveredScripts = SqlMigrationRunner.DiscoverScriptsInOrder(scriptsRootPath, includeBaseline);

        var applied = new List<string>();
        var pendingScripts = new List<string>();
        var seenScripts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (scriptName, _) in discoveredScripts)
        {
            seenScripts.Add(scriptName);
            if (appliedSet.Contains(scriptName))
            {
                applied.Add(scriptName);
            }
            else
            {
                pendingScripts.Add(scriptName);
            }
        }

        foreach (var extraApplied in appliedSet.OrderBy(s => s, StringComparer.OrdinalIgnoreCase))
        {
            if (!seenScripts.Contains(extraApplied))
            {
                applied.Add(extraApplied);
            }
        }

        return new MigrationCheckResult(
            DatabaseName: databaseName,
            DatabaseExists: true,
            SchemaVersionsTableExists: true,
            LegacySchemaWithoutVersionTable: false,
            AppliedScripts: applied,
            PendingScripts: pendingScripts);
    }

    public async Task<MigrationApplyResult> ApplyAsync(
        string targetConnectionString,
        string scriptsRootPath,
        bool createDatabaseIfMissing = false,
        CancellationToken cancellationToken = default)
    {
        var databaseName = ParseAndValidateTargetDatabaseName(targetConnectionString);
        SqlMigrationRunner.PreflightScripts(scriptsRootPath, isFreshInit: true);

        var masterConnectionString = BuildMasterConnectionString(targetConnectionString);
        var databaseExists = await DatabaseExistsAsync(masterConnectionString, databaseName, cancellationToken);
        var databaseCreated = false;

        if (!databaseExists)
        {
            if (!createDatabaseIfMissing)
            {
                throw new InvalidOperationException(
                    $"Target database '{databaseName}' does not exist. Pass --create-db-if-missing to create it explicitly.");
            }

            databaseCreated = await CreateDatabaseIfMissingAsync(masterConnectionString, databaseName, cancellationToken);
            Log(databaseCreated
                ? $"Created target database '{databaseName}'."
                : $"Target database '{databaseName}' already existed.");
        }

        await using var conn = new SqlConnection(targetConnectionString);
        await conn.OpenAsync(cancellationToken);

        var lockAcquired = false;
        try
        {
            await AcquireAppLockAsync(conn, cancellationToken);
            lockAcquired = true;
            Log($"Acquired migration lock '{AppLockResource}'.");

            var hasUsersTable = await TableExistsAsync(conn, "app", "Users", transaction: null, cancellationToken);
            await SqlMigrationRunner.EnsureSchemaVersionTableExistsAsync(conn, cancellationToken);

            var appliedSet = await SqlMigrationRunner.GetAppliedScriptsAsync(conn, cancellationToken);
            var isFreshInit = appliedSet.Contains(BaselineScriptName) || !hasUsersTable;
            var scriptFiles = SqlMigrationRunner.DiscoverScriptsInOrder(scriptsRootPath, isFreshInit);

            var alreadyApplied = new List<string>();
            var newlyApplied = new List<string>();

            foreach (var (scriptName, filePath) in scriptFiles)
            {
                if (appliedSet.Contains(scriptName))
                {
                    alreadyApplied.Add(scriptName);
                    continue;
                }

                var scriptContent = await File.ReadAllTextAsync(filePath, cancellationToken);
                var batches = SqlMigrationRunner.SanitizeAndSplitBatches(scriptContent, databaseName);

                await using var transaction = (SqlTransaction)await conn.BeginTransactionAsync(cancellationToken);
                try
                {
                    foreach (var batch in batches)
                    {
                        await using var cmd = new SqlCommand(batch, conn, transaction)
                        {
                            CommandTimeout = _commandTimeoutSeconds
                        };
                        await cmd.ExecuteNonQueryAsync(cancellationToken);
                    }

                    await SqlMigrationRunner.RecordScriptAppliedAsync(conn, scriptName, transaction, cancellationToken);
                    await transaction.CommitAsync(cancellationToken);

                    appliedSet.Add(scriptName);
                    newlyApplied.Add(scriptName);
                    Log($"Applied: {scriptName} ({batches.Count} batch(es)).");
                }
                catch
                {
                    try
                    {
                        await transaction.RollbackAsync(CancellationToken.None);
                    }
                    catch
                    {
                        // Ignore secondary rollback failures when the transaction was already rolled back or connection dropped.
                    }

                    Log($"Failed and rolled back: {scriptName}.");
                    throw;
                }
            }

            return new MigrationApplyResult(
                DatabaseName: databaseName,
                DatabaseCreated: databaseCreated,
                AlreadyAppliedScripts: alreadyApplied,
                NewlyAppliedScripts: newlyApplied);
        }
        finally
        {
            if (lockAcquired)
            {
                await ReleaseAppLockSafelyAsync(conn);
            }
        }
    }

    public static void ValidateDatabaseName(string? databaseName)
    {
        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new ArgumentException("Database name cannot be null or empty.", nameof(databaseName));
        }

        if (databaseName.Length > 128)
        {
            throw new ArgumentException("Database name cannot exceed 128 characters.", nameof(databaseName));
        }

        if (databaseName.Any(char.IsControl))
        {
            throw new ArgumentException("Database name cannot contain control characters.", nameof(databaseName));
        }

        if (SystemDatabases.Contains(databaseName.Trim()))
        {
            throw new InvalidOperationException(
                $"Refusing to run application migrations against system database '{databaseName}'.");
        }
    }

    public static string EscapeSqlIdentifier(string identifier)
    {
        return identifier.Replace("]", "]]", StringComparison.Ordinal);
    }

    public static string RedactSecrets(string? input, string? knownConnectionString = null)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        var result = input;

        if (!string.IsNullOrWhiteSpace(knownConnectionString))
        {
            result = result.Replace(knownConnectionString, "[REDACTED]", StringComparison.OrdinalIgnoreCase);

            try
            {
                var builder = new SqlConnectionStringBuilder(knownConnectionString);
                if (!string.IsNullOrEmpty(builder.Password) && builder.Password.Length >= 4)
                {
                    result = result.Replace(builder.Password, "[REDACTED]", StringComparison.Ordinal);
                }
            }
            catch
            {
                // Ignore unparseable connection string; regex redaction still applies.
            }
        }

        result = ConnectionSecretRegex.Replace(result, "$1=[REDACTED]");
        return result;
    }

    private static string ParseAndValidateTargetDatabaseName(string targetConnectionString)
    {
        if (string.IsNullOrWhiteSpace(targetConnectionString))
        {
            throw new ArgumentException("Connection string cannot be null or empty.", nameof(targetConnectionString));
        }

        SqlConnectionStringBuilder builder;
        try
        {
            builder = new SqlConnectionStringBuilder(targetConnectionString);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            throw new ArgumentException(
                $"Invalid SQL Server connection string: {RedactSecrets(ex.Message, targetConnectionString)}",
                nameof(targetConnectionString));
        }

        var databaseName = builder.InitialCatalog;
        ValidateDatabaseName(databaseName);
        return databaseName;
    }

    private static string BuildMasterConnectionString(string targetConnectionString)
    {
        var builder = new SqlConnectionStringBuilder(SqlMigrationRunner.BuildConnectionStringWithDatabase(targetConnectionString, "master"));
        if (!string.IsNullOrEmpty(builder.AttachDBFilename))
        {
            builder.AttachDBFilename = string.Empty;
        }

        return builder.ConnectionString;
    }

    private static async Task<bool> DatabaseExistsAsync(
        string masterConnectionString,
        string databaseName,
        CancellationToken cancellationToken)
    {
        await using var masterConn = new SqlConnection(masterConnectionString);
        await masterConn.OpenAsync(cancellationToken);

        await using var cmd = new SqlCommand("SELECT DB_ID(@dbName);", masterConn);
        cmd.Parameters.Add(new SqlParameter("@dbName", SqlDbType.NVarChar, 128) { Value = databaseName });
        var result = await cmd.ExecuteScalarAsync(cancellationToken);
        return result is not null && result is not DBNull;
    }

    private static async Task<bool> CreateDatabaseIfMissingAsync(
        string masterConnectionString,
        string databaseName,
        CancellationToken cancellationToken)
    {
        await using var masterConn = new SqlConnection(masterConnectionString);
        await masterConn.OpenAsync(cancellationToken);

        var escapedIdentifier = EscapeSqlIdentifier(databaseName);
        var createSql = $@"
            IF DB_ID(@dbName) IS NULL
            BEGIN
                CREATE DATABASE [{escapedIdentifier}];
                SELECT CAST(1 AS BIT);
            END
            ELSE
            BEGIN
                SELECT CAST(0 AS BIT);
            END";

        try
        {
            await using var cmd = new SqlCommand(createSql, masterConn);
            cmd.Parameters.Add(new SqlParameter("@dbName", SqlDbType.NVarChar, 128) { Value = databaseName });
            var created = await cmd.ExecuteScalarAsync(cancellationToken);
            return created is true;
        }
        catch (SqlException ex) when (ex.Number == 1801)
        {
            // Another instance created the database concurrently.
            return false;
        }
    }

    private static async Task<bool> TableExistsAsync(
        SqlConnection conn,
        string schemaName,
        string tableName,
        SqlTransaction? transaction,
        CancellationToken cancellationToken)
    {
        const string sql = @"
            SELECT CASE
                WHEN EXISTS (
                    SELECT 1
                    FROM sys.tables t
                    INNER JOIN sys.schemas s ON t.schema_id = s.schema_id
                    WHERE s.name = @schemaName AND t.name = @tableName
                ) THEN CAST(1 AS BIT)
                ELSE CAST(0 AS BIT)
            END;";

        await using var cmd = new SqlCommand(sql, conn, transaction);
        cmd.Parameters.Add(new SqlParameter("@schemaName", SqlDbType.NVarChar, 128) { Value = schemaName });
        cmd.Parameters.Add(new SqlParameter("@tableName", SqlDbType.NVarChar, 128) { Value = tableName });
        var result = await cmd.ExecuteScalarAsync(cancellationToken);
        return result is true;
    }

    private async Task AcquireAppLockAsync(SqlConnection conn, CancellationToken cancellationToken)
    {
        await using var lockCmd = new SqlCommand("sp_getapplock", conn)
        {
            CommandType = CommandType.StoredProcedure,
            CommandTimeout = Math.Max(90, (_lockTimeoutMs / 1000) + 30)
        };

        lockCmd.Parameters.Add(new SqlParameter("@Resource", SqlDbType.NVarChar, 255) { Value = AppLockResource });
        lockCmd.Parameters.Add(new SqlParameter("@LockMode", SqlDbType.VarChar, 32) { Value = AppLockMode });
        lockCmd.Parameters.Add(new SqlParameter("@LockOwner", SqlDbType.VarChar, 32) { Value = AppLockOwner });
        lockCmd.Parameters.Add(new SqlParameter("@LockTimeout", SqlDbType.Int) { Value = _lockTimeoutMs });

        var returnParam = new SqlParameter("@Result", SqlDbType.Int) { Direction = ParameterDirection.ReturnValue };
        lockCmd.Parameters.Add(returnParam);

        await lockCmd.ExecuteNonQueryAsync(cancellationToken);

        var returnCode = Convert.ToInt32(returnParam.Value);
        if (returnCode < 0)
        {
            throw new InvalidOperationException(
                $"Failed to acquire migration lock '{AppLockResource}' (sp_getapplock return code: {returnCode}).");
        }
    }

    private async Task ReleaseAppLockSafelyAsync(SqlConnection conn)
    {
        if (conn.State != ConnectionState.Open)
        {
            SqlConnection.ClearPool(conn);
            return;
        }

        try
        {
            await using var releaseCmd = new SqlCommand("sp_releaseapplock", conn)
            {
                CommandType = CommandType.StoredProcedure,
                CommandTimeout = 30
            };

            releaseCmd.Parameters.Add(new SqlParameter("@Resource", SqlDbType.NVarChar, 255) { Value = AppLockResource });
            releaseCmd.Parameters.Add(new SqlParameter("@LockOwner", SqlDbType.VarChar, 32) { Value = AppLockOwner });

            var returnParam = new SqlParameter("@Result", SqlDbType.Int) { Direction = ParameterDirection.ReturnValue };
            releaseCmd.Parameters.Add(returnParam);

            await releaseCmd.ExecuteNonQueryAsync(CancellationToken.None);

            var returnCode = Convert.ToInt32(returnParam.Value);
            if (returnCode < 0)
            {
                SqlConnection.ClearPool(conn);
            }
            else
            {
                Log($"Released migration lock '{AppLockResource}'.");
            }
        }
        catch
        {
            SqlConnection.ClearPool(conn);
        }
    }

    private void Log(string message)
    {
        _logger?.Invoke(RedactSecrets(message));
    }
}
