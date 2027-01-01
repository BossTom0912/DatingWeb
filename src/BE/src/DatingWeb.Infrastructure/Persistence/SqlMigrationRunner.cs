using System.Text.RegularExpressions;
using DatingWeb.Application.Common;
using Microsoft.Data.SqlClient;

namespace DatingWeb.Infrastructure.Persistence;

public sealed class SqlMigrationRunner : ISqlMigrationRunner
{
    private static readonly Regex AllowedDatabaseNameRegex = new(
        @"^(DatingWeb_Test_|DatingWebTest_)[a-zA-Z0-9_\-]+$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex GoBatchRegex = new(
        @"^\s*GO\s*$",
        RegexOptions.Compiled | RegexOptions.Multiline | RegexOptions.IgnoreCase);

    private static readonly Regex UseDatabaseRegex = new(
        @"^\s*USE\s+\[?[a-zA-Z0-9_\-]+\]?\s*;?\s*$",
        RegexOptions.Compiled | RegexOptions.Multiline | RegexOptions.IgnoreCase);

    private static readonly Regex CreateDatabaseBlockRegex = new(
        @"IF\s+DB_ID\([^)]+\)\s+IS\s+NULL\s+CREATE\s+DATABASE\s+[^;]+;\s*GO?",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public async Task InitializeFreshDatabaseAsync(
        string masterConnectionString,
        string targetDatabaseName,
        string scriptsRootPath,
        CancellationToken cancellationToken = default)
    {
        ValidateTargetDatabaseName(targetDatabaseName);
        PreflightScripts(scriptsRootPath, isFreshInit: true);

        // 1. Create target database from master
        await using (var masterConn = new SqlConnection(masterConnectionString))
        {
            await masterConn.OpenAsync(cancellationToken);
            var createDbSql = $@"
                IF DB_ID(N'{targetDatabaseName}') IS NULL
                BEGIN
                    CREATE DATABASE [{targetDatabaseName}];
                END";

            await using var cmd = new SqlCommand(createDbSql, masterConn);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        // 2. Connect to target database and apply scripts
        var targetConnectionString = BuildConnectionStringWithDatabase(masterConnectionString, targetDatabaseName);
        await ApplyMigrationsInternalAsync(targetConnectionString, targetDatabaseName, scriptsRootPath, isFreshInit: true, cancellationToken);
    }

    public async Task ApplyMigrationsAsync(
        string targetConnectionString,
        string scriptsRootPath,
        CancellationToken cancellationToken = default)
    {
        var builder = new SqlConnectionStringBuilder(targetConnectionString);
        var databaseName = builder.InitialCatalog;
        ValidateTargetDatabaseName(databaseName);
        PreflightScripts(scriptsRootPath, isFreshInit: false);

        await ApplyMigrationsInternalAsync(targetConnectionString, databaseName, scriptsRootPath, isFreshInit: false, cancellationToken);
    }

    public async Task DropDatabaseAsync(
        string masterConnectionString,
        string targetDatabaseName,
        CancellationToken cancellationToken = default)
    {
        ValidateTargetDatabaseName(targetDatabaseName);

        await using var masterConn = new SqlConnection(masterConnectionString);
        await masterConn.OpenAsync(cancellationToken);

        var dropSql = $@"
            IF DB_ID(N'{targetDatabaseName}') IS NOT NULL
            BEGIN
                ALTER DATABASE [{targetDatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE [{targetDatabaseName}];
            END";

        await using var cmd = new SqlCommand(dropSql, masterConn);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public static void ValidateTargetDatabaseName(string databaseName)
    {
        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new ArgumentException("Database name cannot be null or empty.", nameof(databaseName));
        }

        if (databaseName.Equals("DatingWebDb", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Refusing to execute test runner against production database 'DatingWebDb'.");
        }

        if (!AllowedDatabaseNameRegex.IsMatch(databaseName))
        {
            throw new InvalidOperationException(
                $"Database name '{databaseName}' is not allowed. Must start with 'DatingWeb_Test_' or 'DatingWebTest_' to protect non-test databases.");
        }
    }

    public static IReadOnlyList<string> SanitizeAndSplitBatches(string scriptContent, string targetDatabaseName)
    {
        // Remove CREATE DATABASE blocks
        var cleaned = CreateDatabaseBlockRegex.Replace(scriptContent, string.Empty);

        // Remove USE [DatabaseName] lines so the connection stays on the validated target DB
        cleaned = UseDatabaseRegex.Replace(cleaned, string.Empty);

        // Split on GO statements
        var rawBatches = GoBatchRegex.Split(cleaned);
        var result = new List<string>();

        foreach (var batch in rawBatches)
        {
            var trimmed = batch.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed))
            {
                result.Add(trimmed);
            }
        }

        return result;
    }

    private static async Task ApplyMigrationsInternalAsync(
        string targetConnectionString,
        string targetDatabaseName,
        string scriptsRootPath,
        bool isFreshInit,
        CancellationToken cancellationToken)
    {
        await using var conn = new SqlConnection(targetConnectionString);
        await conn.OpenAsync(cancellationToken);

        // Ensure schema tracking table exists
        await EnsureSchemaVersionTableExistsAsync(conn, cancellationToken);

        var appliedScripts = await GetAppliedScriptsAsync(conn, cancellationToken);

        // Collect scripts in strict patch order
        var scriptFiles = DiscoverScriptsInOrder(scriptsRootPath, isFreshInit);

        foreach (var (scriptName, filePath) in scriptFiles)
        {
            if (appliedScripts.Contains(scriptName))
            {
                continue; // Already applied
            }

            var scriptContent = await File.ReadAllTextAsync(filePath, cancellationToken);
            var batches = SanitizeAndSplitBatches(scriptContent, targetDatabaseName);

            foreach (var batch in batches)
            {
                await using var cmd = new SqlCommand(batch, conn);
                cmd.CommandTimeout = 120;
                await cmd.ExecuteNonQueryAsync(cancellationToken);
            }

            // Record in schema versions table
            await RecordScriptAppliedAsync(conn, scriptName, cancellationToken);
            appliedScripts.Add(scriptName);
        }
    }

    internal static async Task EnsureSchemaVersionTableExistsAsync(SqlConnection conn, CancellationToken cancellationToken)
    {
        var sql = @"
            IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = 'app')
            BEGIN
                EXEC('CREATE SCHEMA app');
            END;

            IF OBJECT_ID(N'app.SchemaVersions', N'U') IS NULL
            BEGIN
                CREATE TABLE app.SchemaVersions (
                    Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_SchemaVersions PRIMARY KEY,
                    ScriptName NVARCHAR(255) NOT NULL CONSTRAINT UQ_SchemaVersions_ScriptName UNIQUE,
                    AppliedAt DATETIME2 NOT NULL CONSTRAINT DF_SchemaVersions_AppliedAt DEFAULT SYSUTCDATETIME()
                );
            END;";

        await using var cmd = new SqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    internal static async Task<HashSet<string>> GetAppliedScriptsAsync(SqlConnection conn, CancellationToken cancellationToken)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sql = "SELECT ScriptName FROM app.SchemaVersions;";

        await using var cmd = new SqlCommand(sql, conn);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(reader.GetString(0));
        }

        return result;
    }

    internal static Task RecordScriptAppliedAsync(SqlConnection conn, string scriptName, CancellationToken cancellationToken)
        => RecordScriptAppliedAsync(conn, scriptName, transaction: null, cancellationToken);

    internal static async Task RecordScriptAppliedAsync(
        SqlConnection conn,
        string scriptName,
        SqlTransaction? transaction,
        CancellationToken cancellationToken)
    {
        var sql = "INSERT INTO app.SchemaVersions (ScriptName, AppliedAt) VALUES (@scriptName, SYSUTCDATETIME());";
        await using var cmd = new SqlCommand(sql, conn, transaction);
        cmd.Parameters.AddWithValue("@scriptName", scriptName);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public static void PreflightScripts(string scriptsRootPath, bool isFreshInit)
    {
        if (string.IsNullOrWhiteSpace(scriptsRootPath))
        {
            throw new ArgumentException("Scripts root path cannot be null or empty.", nameof(scriptsRootPath));
        }

        if (!Directory.Exists(scriptsRootPath))
        {
            throw new DirectoryNotFoundException($"Scripts root directory not found: '{scriptsRootPath}'.");
        }

        if (isFreshInit)
        {
            var baseline = Path.Combine(scriptsRootPath, "DB_DATINGWEB_V1.sql");
            if (!File.Exists(baseline))
            {
                throw new FileNotFoundException($"Mandatory baseline script not found: '{baseline}'.", baseline);
            }
        }

        var mandatoryPatches = new[]
        {
            Path.Combine(scriptsRootPath, "2026-07-13-add-pending-registrations.sql"),
            Path.Combine(scriptsRootPath, "2026-07-15-add-couple-disconnection-requests.sql"),
            Path.Combine(scriptsRootPath, "migrations", "2026-11-20-01-g01-core-idempotency-audit-settings.sql"),
            Path.Combine(scriptsRootPath, "migrations", "2026-11-20-02-g02-couple-lifecycle.sql"),
            Path.Combine(scriptsRootPath, "migrations", "2026-11-20-03-g03-files-memory.sql"),
            Path.Combine(scriptsRootPath, "migrations", "2026-11-20-04-g04-food-roulette.sql"),
            Path.Combine(scriptsRootPath, "migrations", "2026-11-20-05-g05-date-planner.sql"),
            Path.Combine(scriptsRootPath, "migrations", "2026-11-20-06-g06-piggy-bank.sql"),
            Path.Combine(scriptsRootPath, "migrations", "2026-11-29-07-g09-hero-sync-and-dateplan-locations.sql"),
            Path.Combine(scriptsRootPath, "migrations", "2026-11-29-08-g10-piggy-dateplan-sync.sql"),
            Path.Combine(scriptsRootPath, "migrations", "2026-12-05-09-security-stamp-invitation-message-dateplan-cancelled.sql"),
            Path.Combine(scriptsRootPath, "migrations", "2026-12-06-10-phase3-manager-admin-ops.sql"),
            Path.Combine(scriptsRootPath, "migrations", "2026-12-07-11-password-reset-tokens.sql"),
            Path.Combine(scriptsRootPath, "migrations", "2027-01-01-12-refresh-token-hash-index-and-report-guard.sql")
        };

        foreach (var patch in mandatoryPatches)
        {
            if (!File.Exists(patch))
            {
                throw new FileNotFoundException($"Mandatory migration script not found: '{patch}'.", patch);
            }
        }
    }

    internal static List<(string ScriptName, string FilePath)> DiscoverScriptsInOrder(string scriptsRootPath, bool isFreshInit)
    {
        var result = new List<(string ScriptName, string FilePath)>();

        // 1. If fresh init, start with baseline V1
        var baselinePath = Path.Combine(scriptsRootPath, "DB_DATINGWEB_V1.sql");
        if (isFreshInit && File.Exists(baselinePath))
        {
            result.Add(("DB_DATINGWEB_V1.sql", baselinePath));
        }

        // 2. Pre-migration patches in docs/DB
        var patch1 = Path.Combine(scriptsRootPath, "2026-07-13-add-pending-registrations.sql");
        if (File.Exists(patch1))
        {
            result.Add(("2026-07-13-add-pending-registrations.sql", patch1));
        }

        var patch2 = Path.Combine(scriptsRootPath, "2026-07-15-add-couple-disconnection-requests.sql");
        if (File.Exists(patch2))
        {
            result.Add(("2026-07-15-add-couple-disconnection-requests.sql", patch2));
        }

        // 3. Versioned migrations in docs/DB/migrations/*.sql ordered by name
        var migrationsDir = Path.Combine(scriptsRootPath, "migrations");
        if (Directory.Exists(migrationsDir))
        {
            var migrationFiles = Directory.GetFiles(migrationsDir, "*.sql")
                .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase);

            foreach (var file in migrationFiles)
            {
                var fileName = Path.GetFileName(file);
                result.Add(($"migrations/{fileName}", file));
            }
        }

        return result;
    }

    internal static string BuildConnectionStringWithDatabase(string baseConnectionString, string databaseName)
    {
        var builder = new SqlConnectionStringBuilder(baseConnectionString)
        {
            InitialCatalog = databaseName
        };
        return builder.ConnectionString;
    }
}
