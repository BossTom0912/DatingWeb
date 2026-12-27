using DatingWeb.Infrastructure.Persistence;
using DatingWeb.Migrator;
using Xunit;

namespace DatingWeb.UnitTests;

public class ProductionSqlMigrationUnitTests
{
    [Fact]
    public void Parse_CheckMode_DefaultsOptionalFlagsToFalse()
    {
        var args = new[]
        {
            "--mode", "check",
            "--connection-string", "Server=localhost;Database=DatingWebDb;Integrated Security=True;"
        };

        var result = MigratorCliParser.Parse(
            args,
            environmentVariableGetter: _ => null,
            baseDirectory: Path.GetTempPath(),
            currentDirectory: Path.GetTempPath());

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Options);
        Assert.Equal(MigratorMode.Check, result.Options.Mode);
        Assert.False(result.Options.CreateDatabaseIfMissing);
        Assert.False(result.Options.FailOnPending);
        Assert.False(result.Options.ShowHelp);
        Assert.Equal("Server=localhost;Database=DatingWebDb;Integrated Security=True;", result.Options.ConnectionString);
    }

    [Theory]
    [InlineData("apply", MigratorMode.Apply)]
    [InlineData("APPLY", MigratorMode.Apply)]
    [InlineData("check", MigratorMode.Check)]
    [InlineData("Check", MigratorMode.Check)]
    public void Parse_AllOptionsAndInlineEquals_ParsedCorrectly(string modeText, MigratorMode expectedMode)
    {
        var args = new[]
        {
            $"--mode={modeText}",
            "--scripts-path=/opt/app/docs/DB",
            "--connection-string=Server=db.internal;Database=DatingWebDb;Integrated Security=True;",
            "--create-db-if-missing",
            "--fail-on-pending"
        };

        var result = MigratorCliParser.Parse(
            args,
            environmentVariableGetter: _ => null);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Options);
        Assert.Equal(expectedMode, result.Options.Mode);
        Assert.Equal("/opt/app/docs/DB", result.Options.ScriptsPath);
        Assert.Equal("Server=db.internal;Database=DatingWebDb;Integrated Security=True;", result.Options.ConnectionString);
        Assert.True(result.Options.CreateDatabaseIfMissing);
        Assert.True(result.Options.FailOnPending);
    }

    [Fact]
    public void Parse_EnvConnectionString_TakesPrecedenceOverCliArgument()
    {
        const string envConn = "Server=env-sql;Database=DatingWebDb;User Id=env_user;Password=EnvSecretValue123!;";
        const string cliConn = "Server=cli-sql;Database=DatingWebDb;User Id=cli_user;Password=CliSecretValue123!;";

        var args = new[]
        {
            "--mode", "apply",
            "--connection-string", cliConn
        };

        var result = MigratorCliParser.Parse(
            args,
            environmentVariableGetter: key => key == MigratorCliParser.ConnectionStringEnvVar ? envConn : null);

        Assert.True(result.IsSuccess);
        Assert.Equal(envConn, result.Options!.ConnectionString);
    }

    [Fact]
    public void Parse_ScriptsPathPrecedence_CliOverridesEnvOverridesDefault()
    {
        var envVars = new Dictionary<string, string?>
        {
            [MigratorCliParser.ConnectionStringEnvVar] = "Server=localhost;Database=DatingWebDb;Integrated Security=True;",
            [MigratorCliParser.ScriptsPathEnvVar] = "/env/docs/DB"
        };

        var fromEnv = MigratorCliParser.Parse(
            new[] { "--mode", "check" },
            environmentVariableGetter: key => envVars.GetValueOrDefault(key));

        Assert.True(fromEnv.IsSuccess);
        Assert.Equal("/env/docs/DB", fromEnv.Options!.ScriptsPath);

        var fromCli = MigratorCliParser.Parse(
            new[] { "--mode", "check", "--scripts-path", "/cli/docs/DB" },
            environmentVariableGetter: key => envVars.GetValueOrDefault(key));

        Assert.True(fromCli.IsSuccess);
        Assert.Equal("/cli/docs/DB", fromCli.Options!.ScriptsPath);
    }

    [Theory]
    [InlineData("-h")]
    [InlineData("--help")]
    public void Parse_HelpFlag_SucceedsWithShowHelp(string flag)
    {
        var result = MigratorCliParser.Parse(new[] { flag }, _ => null);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Options);
        Assert.True(result.Options.ShowHelp);
    }

    [Fact]
    public void Parse_InvalidArguments_ReturnsFailure()
    {
        // Missing --mode
        Assert.False(MigratorCliParser.Parse(
            new[] { "--connection-string", "Server=localhost;Database=DatingWebDb;" },
            _ => null).IsSuccess);

        // Invalid --mode value
        Assert.False(MigratorCliParser.Parse(
            new[] { "--mode", "drop", "--connection-string", "Server=localhost;Database=DatingWebDb;" },
            _ => null).IsSuccess);

        // Missing connection string
        Assert.False(MigratorCliParser.Parse(
            new[] { "--mode", "check" },
            _ => null).IsSuccess);

        // Unknown option
        Assert.False(MigratorCliParser.Parse(
            new[] { "--mode", "check", "--force", "--connection-string", "Server=localhost;Database=DatingWebDb;" },
            _ => null).IsSuccess);

        // Empty arg
        Assert.False(MigratorCliParser.Parse(
            new[] { "" },
            _ => null).IsSuccess);

        // Missing value for --mode / --scripts-path / --connection-string
        Assert.False(MigratorCliParser.Parse(new[] { "--mode" }, _ => null).IsSuccess);
        Assert.False(MigratorCliParser.Parse(new[] { "--mode=" }, _ => null).IsSuccess);
        Assert.False(MigratorCliParser.Parse(new[] { "--mode", "check", "--scripts-path" }, _ => null).IsSuccess);
        Assert.False(MigratorCliParser.Parse(new[] { "--mode", "check", "--connection-string" }, _ => null).IsSuccess);

        // Boolean flags reject inline values
        Assert.False(MigratorCliParser.Parse(
            new[] { "--mode", "apply", "--create-db-if-missing=true", "--connection-string", "Server=localhost;Database=DatingWebDb;" },
            _ => null).IsSuccess);
        Assert.False(MigratorCliParser.Parse(
            new[] { "--mode", "check", "--fail-on-pending=true", "--connection-string", "Server=localhost;Database=DatingWebDb;" },
            _ => null).IsSuccess);
    }

    [Fact]
    public void ResolveDefaultScriptsPath_FindsDocsDbInBaseOrAncestors()
    {
        var root = Path.Combine(Path.GetTempPath(), $"migrator_root_{Guid.NewGuid():N}");
        var baseDocs = Path.Combine(root, "publish", "docs", "DB");
        var repoDocs = Path.Combine(root, "repo", "docs", "DB");
        var nestedCurrent = Path.Combine(root, "repo", "src", "DatingWeb.Migrator");

        Directory.CreateDirectory(baseDocs);
        Directory.CreateDirectory(repoDocs);
        Directory.CreateDirectory(nestedCurrent);

        try
        {
            var fromBase = MigratorCliParser.ResolveDefaultScriptsPath(
                Path.Combine(root, "publish"),
                nestedCurrent);
            Assert.Equal(baseDocs, fromBase);

            var fromAncestor = MigratorCliParser.ResolveDefaultScriptsPath(
                Path.Combine(root, "missing_base"),
                nestedCurrent);
            Assert.Equal(repoDocs, fromAncestor);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void RedactSecrets_RedactsConnectionStringPasswordAndSensitiveKeys()
    {
        const string secretPass = "Super$ecretPass9876!";
        var connStr = $"Server=sql.prod.local;Database=DatingWebDb;User Id=sa_migrator;Password={secretPass};Encrypt=True;";

        var rawMessage =
            $"Failed to open {connStr} with pwd='{secretPass}', uid=admin_user, " +
            "Access Token=tok_abc123, AccountKey=accKey==, SharedAccessKey=sasKey==, ClientSecret=cs_val. " +
            $"Echoed secret: {secretPass}";

        var redacted = ProductionSqlMigrationService.RedactSecrets(rawMessage, connStr);

        Assert.DoesNotContain(secretPass, redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("sa_migrator", redacted, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("admin_user", redacted, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("tok_abc123", redacted, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("accKey==", redacted, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sasKey==", redacted, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("cs_val", redacted, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[REDACTED]", redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void RedactSecrets_HandlesNullEmptyAndUnparseableConnectionString()
    {
        Assert.Equal(string.Empty, ProductionSqlMigrationService.RedactSecrets(null));
        Assert.Equal(string.Empty, ProductionSqlMigrationService.RedactSecrets(string.Empty));

        var badConn = "not-a-valid-conn;;;Password=LeakyPass42;";
        var redacted = ProductionSqlMigrationService.RedactSecrets($"Error using {badConn} (Password=OtherPass99)", badConn);
        Assert.DoesNotContain("LeakyPass42", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("OtherPass99", redacted, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckAsync_InvalidConnectionString_RedactsSecretInExceptionMessage()
    {
        const string secretPass = "TopSecretInvalidCsPass123!";
        var badConn = $"Server=bad;Password={secretPass};UnknownKeywordThatBreaksParsing=1;";
        var service = new ProductionSqlMigrationService();

        var checkEx = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.CheckAsync(badConn, Path.GetTempPath()));
        Assert.DoesNotContain(secretPass, checkEx.Message, StringComparison.Ordinal);

        var applyEx = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.ApplyAsync(badConn, Path.GetTempPath()));
        Assert.DoesNotContain(secretPass, applyEx.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("DatingWebDb")]
    [InlineData("DatingWeb_Prod_01")]
    [InlineData("DatingWeb_Test_Migrator_1")]
    public void ValidateDatabaseName_ValidNames_Pass(string validName)
    {
        ProductionSqlMigrationService.ValidateDatabaseName(validName);
    }

    [Theory]
    [InlineData("master")]
    [InlineData("MASTER")]
    [InlineData(" model ")]
    [InlineData("msdb")]
    [InlineData("tempdb")]
    public void ValidateDatabaseName_SystemDatabase_ThrowsInvalidOperationException(string systemDb)
    {
        Assert.Throws<InvalidOperationException>(() =>
            ProductionSqlMigrationService.ValidateDatabaseName(systemDb));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("bad\nname")]
    public void ValidateDatabaseName_EmptyOrControlChars_ThrowsArgumentException(string? invalidName)
    {
        Assert.Throws<ArgumentException>(() =>
            ProductionSqlMigrationService.ValidateDatabaseName(invalidName));
    }

    [Fact]
    public void ValidateDatabaseName_Exceeds128Chars_ThrowsArgumentException()
    {
        var tooLong = new string('a', 129);
        Assert.Throws<ArgumentException>(() =>
            ProductionSqlMigrationService.ValidateDatabaseName(tooLong));
    }

    [Fact]
    public void EscapeSqlIdentifier_DoublesClosingBracket()
    {
        Assert.Equal("DatingWeb]]Test", ProductionSqlMigrationService.EscapeSqlIdentifier("DatingWeb]Test"));
        Assert.Equal("a]]]]b", ProductionSqlMigrationService.EscapeSqlIdentifier("a]]b"));
    }

    [Fact]
    public void Constructor_InvalidTimeouts_ThrowArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ProductionSqlMigrationService(lockTimeoutMs: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ProductionSqlMigrationService(commandTimeoutSeconds: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ProductionSqlMigrationService(commandTimeoutSeconds: -5));
    }

    [Fact]
    public async Task CheckAsync_And_ApplyAsync_MissingScriptsDirectoryOrPatch_Throws()
    {
        var service = new ProductionSqlMigrationService();
        var connStr = "Server=localhost;Database=DatingWeb_Test_PreflightCheck;Integrated Security=True;TrustServerCertificate=True;";

        var missingDir = Path.Combine(Path.GetTempPath(), $"missing_scripts_{Guid.NewGuid():N}");
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => service.CheckAsync(connStr, missingDir));
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => service.ApplyAsync(connStr, missingDir));

        var partialDir = Path.Combine(Path.GetTempPath(), $"partial_scripts_{Guid.NewGuid():N}");
        var migrationsDir = Path.Combine(partialDir, "migrations");
        Directory.CreateDirectory(migrationsDir);
        try
        {
            // Missing migration 11 (only baseline + 2 patches + 01..10)
            File.WriteAllText(Path.Combine(partialDir, "DB_DATINGWEB_V1.sql"), "-- v1");
            File.WriteAllText(Path.Combine(partialDir, "2026-07-13-add-pending-registrations.sql"), "-- p1");
            File.WriteAllText(Path.Combine(partialDir, "2026-07-15-add-couple-disconnection-requests.sql"), "-- p2");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-01-g01-core-idempotency-audit-settings.sql"), "-- 01");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-02-g02-couple-lifecycle.sql"), "-- 02");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-03-g03-files-memory.sql"), "-- 03");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-04-g04-food-roulette.sql"), "-- 04");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-05-g05-date-planner.sql"), "-- 05");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-20-06-g06-piggy-bank.sql"), "-- 06");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-29-07-g09-hero-sync-and-dateplan-locations.sql"), "-- 07");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-11-29-08-g10-piggy-dateplan-sync.sql"), "-- 08");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-12-05-09-security-stamp-invitation-message-dateplan-cancelled.sql"), "-- 09");
            File.WriteAllText(Path.Combine(migrationsDir, "2026-12-06-10-phase3-manager-admin-ops.sql"), "-- 10");

            var checkEx = await Assert.ThrowsAsync<FileNotFoundException>(() => service.CheckAsync(connStr, partialDir));
            Assert.Contains("2026-12-07-11-password-reset-tokens.sql", checkEx.Message);

            var applyEx = await Assert.ThrowsAsync<FileNotFoundException>(() => service.ApplyAsync(connStr, partialDir));
            Assert.Contains("2026-12-07-11-password-reset-tokens.sql", applyEx.Message);
        }
        finally
        {
            Directory.Delete(partialDir, recursive: true);
        }
    }

    [Fact]
    public void ProductionSqlMigrationService_SourceCode_DoesNotContainDestructiveDatabaseStatements()
    {
        var sourcePath = FindBeFile("src", "DatingWeb.Infrastructure", "Persistence", "ProductionSqlMigrationService.cs");
        Assert.True(File.Exists(sourcePath), $"Expected source file at '{sourcePath}'.");

        var content = File.ReadAllText(sourcePath);

        Assert.DoesNotContain("DROP DATABASE", content, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ALTER DATABASE", content, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SET SINGLE_USER", content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MigratorExitCodes_MatchContract()
    {
        Assert.Equal(0, MigratorExitCodes.Success);
        Assert.Equal(1, MigratorExitCodes.Error);
        Assert.Equal(2, MigratorExitCodes.PendingMigrations);
    }

    private static string FindBeFile(params string[] relativeParts)
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(new[] { current.FullName }.Concat(relativeParts).ToArray());
            if (File.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        return Path.Combine(new[] { Directory.GetCurrentDirectory() }.Concat(relativeParts).ToArray());
    }
}
