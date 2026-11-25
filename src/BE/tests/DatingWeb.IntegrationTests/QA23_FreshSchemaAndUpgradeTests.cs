using DatingWeb.Infrastructure.Persistence;
using DatingWeb.IntegrationTests.Fixtures;
using Microsoft.Data.SqlClient;
using Xunit;

namespace DatingWeb.IntegrationTests;

public class QA23_FreshSchemaAndUpgradeTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _fixture;
    private readonly string _scriptsPath;

    public QA23_FreshSchemaAndUpgradeTests(SqlServerDatabaseFixture fixture)
    {
        _fixture = fixture;
        _scriptsPath = SqlServerDatabaseFixture.FindScriptsRootPath();
    }

    [Fact]
    public async Task QA23_FreshSchema_InitializesAllTablesAndTracksVersions()
    {
        _fixture.AssertAvailable();

        var masterConn = _fixture.MasterConnectionString;
        var targetDb = $"DatingWeb_Test_Fresh_{Guid.NewGuid():N}";
        var runner = new SqlMigrationRunner();

        try
        {
            await runner.InitializeFreshDatabaseAsync(masterConn, targetDb, _scriptsPath);

            var builder = new SqlConnectionStringBuilder(masterConn) { InitialCatalog = targetDb };
            await using var conn = new SqlConnection(builder.ConnectionString);
            await conn.OpenAsync();

            // 1. Verify tables exist
            var expectedTables = new[]
            {
                "Users", "UserProfiles", "Couples", "CoupleMembers",
                "CoupleDisconnectionRequests", "CoupleInvitations",
                "AuditLogs", "Notifications", "NotificationSettings",
                "IdempotencyRecords", "SchemaVersions"
            };

            foreach (var table in expectedTables)
            {
                var checkSql = "SELECT COUNT(1) FROM sys.tables t JOIN sys.schemas s ON t.schema_id = s.schema_id WHERE s.name = 'app' AND t.name = @tableName";
                await using var cmd = new SqlCommand(checkSql, conn);
                cmd.Parameters.AddWithValue("@tableName", table);
                var count = (int)(await cmd.ExecuteScalarAsync())!;
                Assert.True(count == 1, $"Table app.{table} should exist in fresh schema.");
            }

            // 2. Verify new columns in app.AuditLogs
            var checkAuditCol = "SELECT COUNT(1) FROM sys.columns WHERE object_id = OBJECT_ID(N'app.AuditLogs') AND name IN ('EventId', 'CorrelationId', 'RequestPath', 'HttpMethod', 'UserAgent')";
            await using var auditCmd = new SqlCommand(checkAuditCol, conn);
            var auditCols = (int)(await auditCmd.ExecuteScalarAsync())!;
            Assert.Equal(5, auditCols);

            // 3. Verify new columns in app.NotificationSettings
            var checkNotiSetCol = "SELECT COUNT(1) FROM sys.columns WHERE object_id = OBJECT_ID(N'app.NotificationSettings') AND name IN ('EnableCoupleInvitations', 'EnableCoupleDisconnection')";
            await using var notiSetCmd = new SqlCommand(checkNotiSetCol, conn);
            var notiSetCols = (int)(await notiSetCmd.ExecuteScalarAsync())!;
            Assert.Equal(2, notiSetCols);

            // 4. Verify filtered index UX_Notifications_Event_Recipient
            var checkIdx = "SELECT COUNT(1) FROM sys.indexes WHERE name = N'UX_Notifications_Event_Recipient' AND object_id = OBJECT_ID(N'app.Notifications')";
            await using var idxCmd = new SqlCommand(checkIdx, conn);
            var idxCount = (int)(await idxCmd.ExecuteScalarAsync())!;
            Assert.Equal(1, idxCount);

            // 5. Verify schema versions tracked
            var checkVersions = "SELECT COUNT(1) FROM app.SchemaVersions";
            await using var verCmd = new SqlCommand(checkVersions, conn);
            var versionCount = (int)(await verCmd.ExecuteScalarAsync())!;
            Assert.True(versionCount >= 4, "SchemaVersions should track all applied scripts.");
        }
        finally
        {
            await runner.DropDatabaseAsync(masterConn, targetDb);
        }
    }

    [Fact]
    public async Task QA23_UpgradeFromV1_PreservesLegacyDataAndAppliesAllPatches()
    {
        _fixture.AssertAvailable();

        var masterConn = _fixture.MasterConnectionString;
        var targetDb = $"DatingWeb_Test_Upgrade_{Guid.NewGuid():N}";
        var runner = new SqlMigrationRunner();

        try
        {
            // 1. Setup isolated database with V1 schema only (without G01 patch)
            await using (var master = new SqlConnection(masterConn))
            {
                await master.OpenAsync();
                await using var createCmd = new SqlCommand($"CREATE DATABASE [{targetDb}];", master);
                await createCmd.ExecuteNonQueryAsync();
            }

            var builder = new SqlConnectionStringBuilder(masterConn) { InitialCatalog = targetDb };
            var targetConnStr = builder.ConnectionString;

            // Apply baseline V1 + pre-patches (simulate existing V1 production DB)
            var v1Scripts = new[]
            {
                ("DB_DATINGWEB_V1.sql", Path.Combine(_scriptsPath, "DB_DATINGWEB_V1.sql")),
                ("2026-07-13-add-pending-registrations.sql", Path.Combine(_scriptsPath, "2026-07-13-add-pending-registrations.sql")),
                ("2026-07-15-add-couple-disconnection-requests.sql", Path.Combine(_scriptsPath, "2026-07-15-add-couple-disconnection-requests.sql"))
            };

            await using (var v1Conn = new SqlConnection(targetConnStr))
            {
                await v1Conn.OpenAsync();

                // Ensure schema tracking table
                var initVersionSql = @"
                    IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = 'app') EXEC('CREATE SCHEMA app');
                    IF OBJECT_ID(N'app.SchemaVersions', N'U') IS NULL
                    BEGIN
                        CREATE TABLE app.SchemaVersions (
                            Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_SchemaVersions PRIMARY KEY,
                            ScriptName NVARCHAR(255) NOT NULL CONSTRAINT UQ_SchemaVersions_ScriptName UNIQUE,
                            AppliedAt DATETIME2 NOT NULL CONSTRAINT DF_SchemaVersions_AppliedAt DEFAULT SYSUTCDATETIME()
                        );
                    END;";
                await using var initCmd = new SqlCommand(initVersionSql, v1Conn);
                await initCmd.ExecuteNonQueryAsync();

                foreach (var (scriptName, path) in v1Scripts)
                {
                    var content = await File.ReadAllTextAsync(path);
                    var batches = SqlMigrationRunner.SanitizeAndSplitBatches(content, targetDb);
                    foreach (var batch in batches)
                    {
                        await using var cmd = new SqlCommand(batch, v1Conn);
                        await cmd.ExecuteNonQueryAsync();
                    }

                    var recordSql = "INSERT INTO app.SchemaVersions (ScriptName) VALUES (@name);";
                    await using var recordCmd = new SqlCommand(recordSql, v1Conn);
                    recordCmd.Parameters.AddWithValue("@name", scriptName);
                    await recordCmd.ExecuteNonQueryAsync();
                }

                // 2. Seed legacy V1 data
                var legacyUserId = Guid.NewGuid();
                var legacyCoupleId = Guid.NewGuid();

                var seedSql = @"
                    INSERT INTO app.Users (Id, Email, NormalizedEmail, UserName, NormalizedUserName, PasswordHash, Status, CreatedAt, UpdatedAt)
                    VALUES (@userId, 'legacy_v1@example.com', 'LEGACY_V1@EXAMPLE.COM', 'legacy_user', 'LEGACY_USER', 'hash_v1', 1, SYSUTCDATETIME(), SYSUTCDATETIME());

                    INSERT INTO app.Couples (Id, RelationshipStartDate, Status, CreatedAt)
                    VALUES (@coupleId, '2025-01-01', 1, SYSUTCDATETIME());

                    INSERT INTO app.CoupleMembers (Id, CoupleId, UserId, MemberRole, Status, JoinedAt)
                    VALUES (NEWID(), @coupleId, @userId, 1, 1, SYSUTCDATETIME());

                    INSERT INTO app.AuditLogs (Id, ActorUserId, Action, EntityName, CreatedAt)
                    VALUES (NEWID(), @userId, 'User.Login', 'User', SYSUTCDATETIME());

                    INSERT INTO app.Notifications (Id, UserId, Type, Title, Message, CreatedAt)
                    VALUES (NEWID(), @userId, 1, 'Welcome', 'Welcome to Aura V1', SYSUTCDATETIME());

                    INSERT INTO app.NotificationSettings (UserId, EnableAnniversaryReminder, EnableDatePlanReminder, EnablePiggyBankReminder, UpdatedAt)
                    VALUES (@userId, 1, 1, 1, SYSUTCDATETIME());";

                await using var seedCmd = new SqlCommand(seedSql, v1Conn);
                seedCmd.Parameters.AddWithValue("@userId", legacyUserId);
                seedCmd.Parameters.AddWithValue("@coupleId", legacyCoupleId);
                await seedCmd.ExecuteNonQueryAsync();
            }

            // 3. Perform upgrade to G01 via ApplyMigrationsAsync
            await runner.ApplyMigrationsAsync(targetConnStr, _scriptsPath);

            // 4. Assertions: Legacy data preserved + G01 extensions added correctly
            await using (var verifyConn = new SqlConnection(targetConnStr))
            {
                await verifyConn.OpenAsync();

                // Legacy user preserved
                var userCheck = "SELECT COUNT(1) FROM app.Users WHERE Email = 'legacy_v1@example.com'";
                await using var uCmd = new SqlCommand(userCheck, verifyConn);
                Assert.Equal(1, (int)(await uCmd.ExecuteScalarAsync())!);

                // Legacy couple preserved
                var coupleCheck = "SELECT Status FROM app.Couples WHERE RelationshipStartDate = '2025-01-01'";
                await using var cCmd = new SqlCommand(coupleCheck, verifyConn);
                var status = (byte)(await cCmd.ExecuteScalarAsync())!;
                Assert.Equal(1, status);

                // Legacy audit log has EventId NULL
                var auditCheck = "SELECT COUNT(1) FROM app.AuditLogs WHERE Action = 'User.Login' AND EventId IS NULL";
                await using var aCmd = new SqlCommand(auditCheck, verifyConn);
                Assert.Equal(1, (int)(await aCmd.ExecuteScalarAsync())!);

                // Legacy notification has EventId NULL
                var notiCheck = "SELECT COUNT(1) FROM app.Notifications WHERE Title = 'Welcome' AND EventId IS NULL";
                await using var nCmd = new SqlCommand(notiCheck, verifyConn);
                Assert.Equal(1, (int)(await nCmd.ExecuteScalarAsync())!);

                // Legacy notification settings upgraded with default 1 for new columns
                var setCheck = "SELECT EnableCoupleInvitations, EnableCoupleDisconnection FROM app.NotificationSettings WHERE UserId = (SELECT Id FROM app.Users WHERE Email = 'legacy_v1@example.com')";
                await using var sCmd = new SqlCommand(setCheck, verifyConn);
                await using var reader = await sCmd.ExecuteReaderAsync();
                Assert.True(await reader.ReadAsync());
                Assert.True(reader.GetBoolean(0)); // EnableCoupleInvitations == 1
                Assert.True(reader.GetBoolean(1)); // EnableCoupleDisconnection == 1
                await reader.CloseAsync();

                // IdempotencyRecords table created and can be queried
                var idemCheck = "SELECT COUNT(1) FROM sys.tables t JOIN sys.schemas s ON t.schema_id = s.schema_id WHERE s.name = 'app' AND t.name = 'IdempotencyRecords'";
                await using var idCmd = new SqlCommand(idemCheck, verifyConn);
                Assert.Equal(1, (int)(await idCmd.ExecuteScalarAsync())!);

                // Versions list contains all 4 scripts
                var versionsCheck = "SELECT ScriptName FROM app.SchemaVersions ORDER BY Id";
                await using var vCmd = new SqlCommand(versionsCheck, verifyConn);
                await using var vReader = await vCmd.ExecuteReaderAsync();
                var versions = new List<string>();
                while (await vReader.ReadAsync())
                {
                    versions.Add(vReader.GetString(0));
                }

                Assert.Equal(5, versions.Count);
                Assert.Equal("DB_DATINGWEB_V1.sql", versions[0]);
                Assert.Equal("2026-07-13-add-pending-registrations.sql", versions[1]);
                Assert.Equal("2026-07-15-add-couple-disconnection-requests.sql", versions[2]);
                Assert.Equal("migrations/2026-11-20-01-g01-core-idempotency-audit-settings.sql", versions[3]);
                Assert.Equal("migrations/2026-11-20-02-g02-couple-lifecycle.sql", versions[4]);
            }
        }
        finally
        {
            await runner.DropDatabaseAsync(masterConn, targetDb);
        }
    }

    [Fact]
    public async Task QA23_RerunSafety_SqlScriptAndRunnerAreIdempotent()
    {
        _fixture.AssertAvailable();

        var masterConn = _fixture.MasterConnectionString;
        var targetDb = $"DatingWeb_Test_Rerun_{Guid.NewGuid():N}";
        var runner = new SqlMigrationRunner();

        try
        {
            // 1. Initialize fresh DB
            await runner.InitializeFreshDatabaseAsync(masterConn, targetDb, _scriptsPath);

            var builder = new SqlConnectionStringBuilder(masterConn) { InitialCatalog = targetDb };
            var targetConnStr = builder.ConnectionString;

            // 2. Runner rerun: run ApplyMigrationsAsync second time -> must succeed without modifying versions
            await runner.ApplyMigrationsAsync(targetConnStr, _scriptsPath);

            await using (var conn = new SqlConnection(targetConnStr))
            {
                await conn.OpenAsync();

                var checkVersions = "SELECT COUNT(1) FROM app.SchemaVersions";
                await using var verCmd = new SqlCommand(checkVersions, conn);
                var versionCount = (int)(await verCmd.ExecuteScalarAsync())!;
                Assert.Equal(5, versionCount);

                // 3. Direct SQL script rerun: execute raw batches of G01 & G02 migration scripts a second time directly
                // Proves the SQL script itself is idempotent (IF NOT EXISTS checks for tables, columns, indexes, FKs)
                var g01ScriptPath = Path.Combine(_scriptsPath, "migrations", "2026-11-20-01-g01-core-idempotency-audit-settings.sql");
                var g01Content = await File.ReadAllTextAsync(g01ScriptPath);
                var batches = SqlMigrationRunner.SanitizeAndSplitBatches(g01Content, targetDb);

                foreach (var batch in batches)
                {
                    await using var rawCmd = new SqlCommand(batch, conn);
                    await rawCmd.ExecuteNonQueryAsync(); // Must not throw object already exists error
                }

                var g02ScriptPath = Path.Combine(_scriptsPath, "migrations", "2026-11-20-02-g02-couple-lifecycle.sql");
                var g02Content = await File.ReadAllTextAsync(g02ScriptPath);
                var g02Batches = SqlMigrationRunner.SanitizeAndSplitBatches(g02Content, targetDb);

                foreach (var batch in g02Batches)
                {
                    await using var rawCmd = new SqlCommand(batch, conn);
                    await rawCmd.ExecuteNonQueryAsync(); // Must not throw object already exists error
                }

                // Verify version count remains exactly 5 after direct script execution
                var checkVersionsAfter = "SELECT COUNT(1) FROM app.SchemaVersions";
                await using var verCmdAfter = new SqlCommand(checkVersionsAfter, conn);
                Assert.Equal(5, (int)(await verCmdAfter.ExecuteScalarAsync())!);
            }
        }
        finally
        {
            await runner.DropDatabaseAsync(masterConn, targetDb);
        }
    }

    [Fact]
    public void QA23_ConfigFailFast_RejectsProductionDatabase()
    {
        Assert.Throws<InvalidOperationException>(() =>
            SqlMigrationRunner.ValidateTargetDatabaseName("DatingWebDb"));

        Assert.Throws<InvalidOperationException>(() =>
            SqlMigrationRunner.ValidateTargetDatabaseName("datingwebdb"));

        Assert.Throws<InvalidOperationException>(() =>
            SqlMigrationRunner.ValidateTargetDatabaseName("UnknownUserDatabase"));
    }
}
