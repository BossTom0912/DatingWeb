using System.Data;
using DatingWeb.Infrastructure.Persistence;
using DatingWeb.IntegrationTests.Fixtures;
using Microsoft.Data.SqlClient;
using Xunit;

namespace DatingWeb.IntegrationTests;

public class QA28_ProductionMigratorIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _fixture;
    private readonly string _scriptsPath;

    public QA28_ProductionMigratorIntegrationTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
        _scriptsPath = SqlServerDatabaseFixture.FindScriptsRootPath();
    }

    [Fact]
    public async Task QA28_CheckMode_WhenDatabaseMissing_DoesNotCreateDatabase_AndReportsAllPending()
    {
        _fixture.AssertAvailable();

        var targetDb = NewTestDbName("CheckMissing");
        var targetConn = BuildTargetConnectionString(targetDb);
        var service = new ProductionSqlMigrationService();

        try
        {
            var result = await service.CheckAsync(targetConn, _scriptsPath);

            Assert.Equal(targetDb, result.DatabaseName);
            Assert.False(result.DatabaseExists);
            Assert.False(result.SchemaVersionsTableExists);
            Assert.False(result.LegacySchemaWithoutVersionTable);
            Assert.Empty(result.AppliedScripts);
            Assert.Equal(15, result.PendingScripts.Count);
            Assert.True(result.HasPendingMigrations);
            Assert.Equal("DB_DATINGWEB_V1.sql", result.PendingScripts[0]);
            Assert.Equal("migrations/2027-01-01-12-refresh-token-hash-index-and-report-guard.sql", result.PendingScripts[^1]);

            Assert.False(await DatabaseExistsAsync(targetDb));
        }
        finally
        {
            await DropTestDbSafelyAsync(targetDb);
        }
    }

    [Fact]
    public async Task QA28_CheckMode_WhenDatabaseExistsWithoutSchemaVersions_DoesNotCreateTable()
    {
        _fixture.AssertAvailable();

        var targetDb = NewTestDbName("CheckEmptyDb");
        var targetConn = BuildTargetConnectionString(targetDb);
        var service = new ProductionSqlMigrationService();

        try
        {
            await CreateEmptyDatabaseAsync(targetDb);

            var result = await service.CheckAsync(targetConn, _scriptsPath);

            Assert.True(result.DatabaseExists);
            Assert.False(result.SchemaVersionsTableExists);
            Assert.False(result.LegacySchemaWithoutVersionTable);
            Assert.Empty(result.AppliedScripts);
            Assert.Equal(15, result.PendingScripts.Count);

            Assert.False(await TableExistsAsync(targetConn, "app", "SchemaVersions"));
            Assert.False(await SchemaExistsAsync(targetConn, "app"));
        }
        finally
        {
            await DropTestDbSafelyAsync(targetDb);
        }
    }

    [Fact]
    public async Task QA28_CheckMode_LegacySchemaWithoutVersionTable_ExcludesBaselineAndDoesNotMutate()
    {
        _fixture.AssertAvailable();

        var targetDb = NewTestDbName("LegacyCheck");
        var targetConn = BuildTargetConnectionString(targetDb);
        var service = new ProductionSqlMigrationService();

        try
        {
            await CreateEmptyDatabaseAsync(targetDb);

            // Apply baseline V1 directly without creating app.SchemaVersions
            var v1Path = Path.Combine(_scriptsPath, "DB_DATINGWEB_V1.sql");
            var v1Batches = SqlMigrationRunner.SanitizeAndSplitBatches(await File.ReadAllTextAsync(v1Path), targetDb);
            await using (var conn = new SqlConnection(targetConn))
            {
                await conn.OpenAsync();
                foreach (var batch in v1Batches)
                {
                    await using var cmd = new SqlCommand(batch, conn) { CommandTimeout = 120 };
                    await cmd.ExecuteNonQueryAsync();
                }
            }

            var check = await service.CheckAsync(targetConn, _scriptsPath);

            Assert.True(check.DatabaseExists);
            Assert.False(check.SchemaVersionsTableExists);
            Assert.True(check.LegacySchemaWithoutVersionTable);
            Assert.Empty(check.AppliedScripts);
            Assert.Equal(14, check.PendingScripts.Count);
            Assert.DoesNotContain("DB_DATINGWEB_V1.sql", check.PendingScripts, StringComparer.OrdinalIgnoreCase);

            // Check must not have created app.SchemaVersions
            Assert.False(await TableExistsAsync(targetConn, "app", "SchemaVersions"));
        }
        finally
        {
            await DropTestDbSafelyAsync(targetDb);
        }
    }

    [Fact]
    public async Task QA28_Apply_WithoutCreateFlag_WhenDatabaseMissing_ThrowsAndDoesNotCreateDatabase()
    {
        _fixture.AssertAvailable();

        var targetDb = NewTestDbName("NoCreate");
        var targetConn = BuildTargetConnectionString(targetDb);
        var service = new ProductionSqlMigrationService();

        try
        {
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.ApplyAsync(targetConn, _scriptsPath, createDatabaseIfMissing: false));

            Assert.Contains("--create-db-if-missing", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.False(await DatabaseExistsAsync(targetDb));
        }
        finally
        {
            await DropTestDbSafelyAsync(targetDb);
        }
    }

    [Fact]
    public async Task QA28_FreshApply_CreatesDatabaseAppliesV1To11_ThenSecondApplyIsIdempotent()
    {
        _fixture.AssertAvailable();

        var targetDb = NewTestDbName("FreshIdem");
        var targetConn = BuildTargetConnectionString(targetDb);
        var logs = new List<string>();
        var service = new ProductionSqlMigrationService(msg => logs.Add(msg));

        try
        {
            // 1. Fresh apply with explicit DB creation
            var firstApply = await service.ApplyAsync(targetConn, _scriptsPath, createDatabaseIfMissing: true);

            Assert.Equal(targetDb, firstApply.DatabaseName);
            Assert.True(firstApply.DatabaseCreated);
            Assert.Empty(firstApply.AlreadyAppliedScripts);
            Assert.Equal(15, firstApply.NewlyAppliedScripts.Count);
            Assert.Equal("DB_DATINGWEB_V1.sql", firstApply.NewlyAppliedScripts[0]);
            Assert.Equal("migrations/2027-01-01-12-refresh-token-hash-index-and-report-guard.sql", firstApply.NewlyAppliedScripts[^1]);

            Assert.True(await TableExistsAsync(targetConn, "app", "Users"));
            Assert.True(await TableExistsAsync(targetConn, "app", "PasswordResetTokens"));
            Assert.Equal(15, await CountSchemaVersionsAsync(targetConn));

            // 2. Check mode after apply -> 15 applied, 0 pending
            var checkAfter = await service.CheckAsync(targetConn, _scriptsPath);
            Assert.True(checkAfter.DatabaseExists);
            Assert.True(checkAfter.SchemaVersionsTableExists);
            Assert.False(checkAfter.HasPendingMigrations);
            Assert.Equal(15, checkAfter.AppliedScripts.Count);
            Assert.Empty(checkAfter.PendingScripts);

            // 3. Second apply -> idempotent (0 newly applied, 15 already applied)
            var secondApply = await service.ApplyAsync(targetConn, _scriptsPath, createDatabaseIfMissing: false);
            Assert.False(secondApply.DatabaseCreated);
            Assert.Equal(15, secondApply.AlreadyAppliedScripts.Count);
            Assert.Empty(secondApply.NewlyAppliedScripts);
            Assert.Equal(15, await CountSchemaVersionsAsync(targetConn));

            // 4. Logs never leak connection string
            Assert.NotEmpty(logs);
            Assert.All(logs, line =>
            {
                Assert.DoesNotContain("Password=", line, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Integrated Security=", line, StringComparison.OrdinalIgnoreCase);
            });
        }
        finally
        {
            await DropTestDbSafelyAsync(targetDb);
        }
    }

    [Fact]
    public async Task QA28_ConcurrentApply_SerializedByAppLock_NoDuplicateKeyViolation()
    {
        _fixture.AssertAvailable();

        var targetDb = NewTestDbName("Concurrent");
        var targetConn = BuildTargetConnectionString(targetDb);

        try
        {
            await CreateEmptyDatabaseAsync(targetDb);

            using var barrier = new Barrier(2);
            var service1 = new ProductionSqlMigrationService(lockTimeoutMs: 60_000);
            var service2 = new ProductionSqlMigrationService(lockTimeoutMs: 60_000);

            var task1 = Task.Run(async () =>
            {
                barrier.SignalAndWait(TimeSpan.FromSeconds(10));
                return await service1.ApplyAsync(targetConn, _scriptsPath, createDatabaseIfMissing: false);
            });

            var task2 = Task.Run(async () =>
            {
                barrier.SignalAndWait(TimeSpan.FromSeconds(10));
                return await service2.ApplyAsync(targetConn, _scriptsPath, createDatabaseIfMissing: false);
            });

            var results = await Task.WhenAll(task1, task2);

            // Exactly one runner should have applied all 15 scripts; the second should see all 15 already applied
            var totalNewlyApplied = results[0].NewlyAppliedScripts.Count + results[1].NewlyAppliedScripts.Count;
            Assert.Equal(15, totalNewlyApplied);
            Assert.Contains(results, r => r.NewlyAppliedScripts.Count == 15 && r.AlreadyAppliedScripts.Count == 0);
            Assert.Contains(results, r => r.NewlyAppliedScripts.Count == 0 && r.AlreadyAppliedScripts.Count == 15);
            Assert.Equal(15, await CountSchemaVersionsAsync(targetConn));
        }
        finally
        {
            await DropTestDbSafelyAsync(targetDb);
        }
    }

    [Fact]
    public async Task QA28_AppLockTimeout_WhenExclusiveLockHeld_ThrowsNegativeReturnCode()
    {
        _fixture.AssertAvailable();

        var targetDb = NewTestDbName("LockTimeout");
        var targetConn = BuildTargetConnectionString(targetDb);

        try
        {
            await CreateEmptyDatabaseAsync(targetDb);

            await using var holderConn = new SqlConnection(targetConn);
            await holderConn.OpenAsync();

            // Hold the exact migration app lock on another session
            await using (var lockCmd = new SqlCommand("sp_getapplock", holderConn) { CommandType = CommandType.StoredProcedure })
            {
                lockCmd.Parameters.Add(new SqlParameter("@Resource", SqlDbType.NVarChar, 255) { Value = ProductionSqlMigrationService.AppLockResource });
                lockCmd.Parameters.Add(new SqlParameter("@LockMode", SqlDbType.VarChar, 32) { Value = ProductionSqlMigrationService.AppLockMode });
                lockCmd.Parameters.Add(new SqlParameter("@LockOwner", SqlDbType.VarChar, 32) { Value = ProductionSqlMigrationService.AppLockOwner });
                lockCmd.Parameters.Add(new SqlParameter("@LockTimeout", SqlDbType.Int) { Value = 5000 });
                var ret = new SqlParameter("@Result", SqlDbType.Int) { Direction = ParameterDirection.ReturnValue };
                lockCmd.Parameters.Add(ret);

                await lockCmd.ExecuteNonQueryAsync();
                Assert.True(Convert.ToInt32(ret.Value) >= 0);
            }

            try
            {
                var service = new ProductionSqlMigrationService(lockTimeoutMs: 500);
                var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    service.ApplyAsync(targetConn, _scriptsPath, createDatabaseIfMissing: false));

                Assert.Contains("sp_getapplock return code: -1", ex.Message, StringComparison.OrdinalIgnoreCase);
            }
            finally
            {
                await using var releaseCmd = new SqlCommand("sp_releaseapplock", holderConn) { CommandType = CommandType.StoredProcedure };
                releaseCmd.Parameters.Add(new SqlParameter("@Resource", SqlDbType.NVarChar, 255) { Value = ProductionSqlMigrationService.AppLockResource });
                releaseCmd.Parameters.Add(new SqlParameter("@LockOwner", SqlDbType.VarChar, 32) { Value = ProductionSqlMigrationService.AppLockOwner });
                await releaseCmd.ExecuteNonQueryAsync();
            }
        }
        finally
        {
            await DropTestDbSafelyAsync(targetDb);
        }
    }

    [Fact]
    public async Task QA28_FailingBatch2_RollsBackBatch1DdlAndDml_AndSkipsSchemaVersionsInsert()
    {
        _fixture.AssertAvailable();

        var targetDb = NewTestDbName("Rollback");
        var targetConn = BuildTargetConnectionString(targetDb);
        var tempScriptsDir = Path.Combine(Path.GetTempPath(), $"migrator_rollback_{Guid.NewGuid():N}");
        const string failingScriptName = "migrations/2026-12-99-99-failing-rollback-probe.sql";
        const string markerCode = "RB_PROBE_99";

        try
        {
            // 1. Apply valid V1..12 first
            var service = new ProductionSqlMigrationService();
            var baselineApply = await service.ApplyAsync(targetConn, _scriptsPath, createDatabaseIfMissing: true);
            Assert.Equal(15, baselineApply.NewlyAppliedScripts.Count);

            // 2. Copy all real SQL scripts into temp directory and append a script that fails in batch 2
            CopySqlScriptsTree(_scriptsPath, tempScriptsDir);
            var failingScriptContent = $@"
CREATE TABLE app.RollbackProbe (
    Id INT NOT NULL PRIMARY KEY,
    Note NVARCHAR(50) NOT NULL
);
INSERT INTO app.RollbackProbe (Id, Note) VALUES (1, N'batch1');
INSERT INTO app.FoodCategories (Id, Code, Name, IsActive)
VALUES (NEWID(), N'{markerCode}', N'Rollback Probe Category', 1);
GO

INSERT INTO app.RollbackProbe (Id, Note) VALUES (2, N'batch2');
THROW 50001, 'Simulated failure in batch 2', 1;
GO
";
            var failingPath = Path.Combine(tempScriptsDir, "migrations", "2026-12-99-99-failing-rollback-probe.sql");
            await File.WriteAllTextAsync(failingPath, failingScriptContent);

            // 3. Apply should fail with SqlException #50001
            var sqlEx = await Assert.ThrowsAsync<SqlException>(() =>
                service.ApplyAsync(targetConn, tempScriptsDir, createDatabaseIfMissing: false));
            Assert.Equal(50001, sqlEx.Number);

            // 4. Verify complete rollback of batch 1 DDL & DML and NO entry in app.SchemaVersions
            Assert.False(await TableExistsAsync(targetConn, "app", "RollbackProbe"));
            Assert.Equal(0, await CountFoodCategoryByCodeAsync(targetConn, markerCode));
            Assert.Equal(15, await CountSchemaVersionsAsync(targetConn));
            Assert.False(await SchemaVersionExistsAsync(targetConn, failingScriptName));
        }
        finally
        {
            if (Directory.Exists(tempScriptsDir))
            {
                Directory.Delete(tempScriptsDir, recursive: true);
            }

            await DropTestDbSafelyAsync(targetDb);
        }
    }

    private string NewTestDbName(string suffix)
    {
        var name = $"DatingWeb_Test_Migrator_{suffix}_{Guid.NewGuid():N}";
        return name.Length <= 64 ? name : name[..64];
    }

    private string BuildTargetConnectionString(string databaseName)
    {
        var builder = new SqlConnectionStringBuilder(_fixture.MasterConnectionString)
        {
            InitialCatalog = databaseName
        };
        return builder.ConnectionString;
    }

    private async Task<bool> DatabaseExistsAsync(string databaseName)
    {
        await using var conn = new SqlConnection(_fixture.MasterConnectionString);
        await conn.OpenAsync();
        await using var cmd = new SqlCommand("SELECT DB_ID(@dbName);", conn);
        cmd.Parameters.Add(new SqlParameter("@dbName", SqlDbType.NVarChar, 128) { Value = databaseName });
        var result = await cmd.ExecuteScalarAsync();
        return result is not null && result is not DBNull;
    }

    private async Task CreateEmptyDatabaseAsync(string databaseName)
    {
        SqlMigrationRunner.ValidateTargetDatabaseName(databaseName);
        var escaped = ProductionSqlMigrationService.EscapeSqlIdentifier(databaseName);
        await using var conn = new SqlConnection(_fixture.MasterConnectionString);
        await conn.OpenAsync();
        await using var cmd = new SqlCommand($"CREATE DATABASE [{escaped}];", conn);
        await cmd.ExecuteNonQueryAsync();
    }

    private async Task DropTestDbSafelyAsync(string databaseName)
    {
        try
        {
            var runner = new SqlMigrationRunner();
            await runner.DropDatabaseAsync(_fixture.MasterConnectionString, databaseName);
        }
        catch
        {
            // Best-effort cleanup for test DBs only
        }
    }

    private static async Task<bool> SchemaExistsAsync(string connectionString, string schemaName)
    {
        await using var conn = new SqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = new SqlCommand("SELECT COUNT(1) FROM sys.schemas WHERE name = @schemaName;", conn);
        cmd.Parameters.Add(new SqlParameter("@schemaName", SqlDbType.NVarChar, 128) { Value = schemaName });
        return Convert.ToInt32(await cmd.ExecuteScalarAsync()) > 0;
    }

    private static async Task<bool> TableExistsAsync(string connectionString, string schemaName, string tableName)
    {
        await using var conn = new SqlConnection(connectionString);
        await conn.OpenAsync();
        const string sql = @"
            SELECT COUNT(1)
            FROM sys.tables t
            INNER JOIN sys.schemas s ON t.schema_id = s.schema_id
            WHERE s.name = @schemaName AND t.name = @tableName;";
        await using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.Add(new SqlParameter("@schemaName", SqlDbType.NVarChar, 128) { Value = schemaName });
        cmd.Parameters.Add(new SqlParameter("@tableName", SqlDbType.NVarChar, 128) { Value = tableName });
        return Convert.ToInt32(await cmd.ExecuteScalarAsync()) > 0;
    }

    private static async Task<int> CountSchemaVersionsAsync(string connectionString)
    {
        await using var conn = new SqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = new SqlCommand("SELECT COUNT(1) FROM app.SchemaVersions;", conn);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    private static async Task<bool> SchemaVersionExistsAsync(string connectionString, string scriptName)
    {
        await using var conn = new SqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = new SqlCommand("SELECT COUNT(1) FROM app.SchemaVersions WHERE ScriptName = @scriptName;", conn);
        cmd.Parameters.Add(new SqlParameter("@scriptName", SqlDbType.NVarChar, 255) { Value = scriptName });
        return Convert.ToInt32(await cmd.ExecuteScalarAsync()) > 0;
    }

    private static async Task<int> CountFoodCategoryByCodeAsync(string connectionString, string code)
    {
        await using var conn = new SqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = new SqlCommand("SELECT COUNT(1) FROM app.FoodCategories WHERE Code = @code;", conn);
        cmd.Parameters.Add(new SqlParameter("@code", SqlDbType.NVarChar, 50) { Value = code });
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    private static void CopySqlScriptsTree(string sourceDir, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);
        foreach (var file in Directory.GetFiles(sourceDir, "*.sql"))
        {
            File.Copy(file, Path.Combine(destinationDir, Path.GetFileName(file)), overwrite: true);
        }

        foreach (var subDir in Directory.GetDirectories(sourceDir))
        {
            var targetSubDir = Path.Combine(destinationDir, Path.GetFileName(subDir));
            CopySqlScriptsTree(subDir, targetSubDir);
        }
    }
}
