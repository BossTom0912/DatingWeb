using DatingWeb.Infrastructure.Persistence;
using DatingWeb.IntegrationTests.Fixtures;
using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;
using Xunit;

namespace DatingWeb.IntegrationTests;

public class SqlServerDatabaseFixtureCleanupTests : IAsyncLifetime
{
    private IAsyncDisposable? _observationContainer;
    private string _masterConnectionString = string.Empty;
    private bool _isAvailable;
    private string? _unavailableReason;

    public async Task InitializeAsync()
    {
        var result = await SqlServerInfrastructureResolver.ResolveAsync();
        if (result.IsSuccess)
        {
            _masterConnectionString = result.MasterConnectionString;
            _observationContainer = result.Container;
            _isAvailable = true;
        }
        else
        {
            _isAvailable = false;
            _unavailableReason = result.ErrorMessage;
        }
    }

    public async Task DisposeAsync()
    {
        if (_observationContainer != null)
        {
            try
            {
                await _observationContainer.DisposeAsync();
                _observationContainer = null;
            }
            catch
            {
                // Best effort container cleanup
            }
        }
    }

    private void AssertInfrastructureAvailable()
    {
        if (!_isAvailable)
        {
            Assert.Fail($"BLOCKED: {_unavailableReason}");
        }
    }

    private SqlServerDatabaseFixture CreateFixture(string? customScriptsPath = null)
    {
        return new SqlServerDatabaseFixture(customScriptsPath, _masterConnectionString);
    }

    [Fact]
    public async Task Fixture_SuccessfulInit_ThenDispose_DropsTestDatabase()
    {
        AssertInfrastructureAvailable();

        SqlServerDatabaseFixture? fixture = null;
        try
        {
            fixture = CreateFixture();
            await fixture.InitializeAsync();
            fixture.AssertAvailable();

            var dbName = fixture.DatabaseName;

            // Verify DB exists on SQL Server
            await using (var conn = new SqlConnection(_masterConnectionString))
            {
                await conn.OpenAsync();
                await using var cmd = new SqlCommand($"SELECT DB_ID(N'{dbName}')", conn);
                var dbId = await cmd.ExecuteScalarAsync();
                Assert.NotNull(dbId);
                Assert.NotEqual(DBNull.Value, dbId);
            }

            // Dispose fixture at verification point
            await fixture.DisposeAsync();

            // Verify DB is dropped on SQL Server
            await using (var conn = new SqlConnection(_masterConnectionString))
            {
                await conn.OpenAsync();
                await using var cmd = new SqlCommand($"SELECT DB_ID(N'{dbName}')", conn);
                var dbId = await cmd.ExecuteScalarAsync();
                Assert.True(dbId == null || dbId == DBNull.Value, $"Database {dbName} should be dropped after DisposeAsync.");
            }
        }
        finally
        {
            if (fixture != null)
            {
                try
                {
                    await fixture.DisposeAsync();
                }
                catch
                {
                    // Fallback cleanup in finally must not mask original test failure
                }
            }
        }
    }

    [Fact]
    public async Task Fixture_DatabaseCreated_ThenMigrationFails_DisposeStillDropsDatabase()
    {
        AssertInfrastructureAvailable();

        // 1. Prepare temporary script directory with valid baseline and mandatory patches,
        // but inject a faulty migration script with syntax error
        var tempDir = Path.Combine(Path.GetTempPath(), $"faulty_scripts_{Guid.NewGuid():N}");
        var migrationsDir = Path.Combine(tempDir, "migrations");
        SqlServerDatabaseFixture? fixture = null;

        try
        {
            Directory.CreateDirectory(migrationsDir);
            var realScriptsDir = SqlServerDatabaseFixture.FindScriptsRootPath();

            // Copy baseline and pre-patches
            File.Copy(Path.Combine(realScriptsDir, "DB_DATINGWEB_V1.sql"), Path.Combine(tempDir, "DB_DATINGWEB_V1.sql"));
            File.Copy(Path.Combine(realScriptsDir, "2026-07-13-add-pending-registrations.sql"), Path.Combine(tempDir, "2026-07-13-add-pending-registrations.sql"));
            File.Copy(Path.Combine(realScriptsDir, "2026-07-15-add-couple-disconnection-requests.sql"), Path.Combine(tempDir, "2026-07-15-add-couple-disconnection-requests.sql"));
            File.Copy(Path.Combine(realScriptsDir, "migrations", "2026-11-20-01-g01-core-idempotency-audit-settings.sql"), Path.Combine(migrationsDir, "2026-11-20-01-g01-core-idempotency-audit-settings.sql"));
            File.Copy(Path.Combine(realScriptsDir, "migrations", "2026-11-20-02-g02-couple-lifecycle.sql"), Path.Combine(migrationsDir, "2026-11-20-02-g02-couple-lifecycle.sql"));

            // Add faulty migration that causes SQL error during migration execution (AFTER database creation)
            File.WriteAllText(Path.Combine(migrationsDir, "9999-99-99-faulty-script.sql"), "SYNTAX_ERROR_CAUSING_MIGRATION_FAILURE_ON_PURPOSE;");

            // 2. Initialize fixture using custom faulty scripts path
            fixture = CreateFixture(tempDir);
            await fixture.InitializeAsync();

            var dbName = fixture.DatabaseName;

            // Assert initialization failed
            Assert.False(fixture.IsAvailable, "Fixture must not be available when migration fails.");
            Assert.NotNull(fixture.UnavailableReason);
            Assert.Contains($"Failed to initialize test database '{dbName}'", fixture.UnavailableReason);

            // Assert that the database WAS created on master before the migration step failed
            await using (var conn = new SqlConnection(_masterConnectionString))
            {
                await conn.OpenAsync();
                await using var cmd = new SqlCommand($"SELECT DB_ID(N'{dbName}')", conn);
                var dbId = await cmd.ExecuteScalarAsync();
                Assert.True(dbId != null && dbId != DBNull.Value, $"Database {dbName} should exist right after failed migration before dispose.");
            }

            // 3. Dispose fixture at verification point
            await fixture.DisposeAsync();

            // 4. Assert that the partially-created database WAS CLEANED UP after dispose
            await using (var conn = new SqlConnection(_masterConnectionString))
            {
                await conn.OpenAsync();
                await using var cmd = new SqlCommand($"SELECT DB_ID(N'{dbName}')", conn);
                var dbId = await cmd.ExecuteScalarAsync();
                Assert.True(dbId == null || dbId == DBNull.Value, $"Database {dbName} should be dropped after DisposeAsync even though migration failed.");
            }

            // Failure reason remains intact
            Assert.False(fixture.IsAvailable);
            Assert.Contains("Failed to initialize test database", fixture.UnavailableReason);
        }
        finally
        {
            // 1. Dispose fixture FIRST before deleting temporary scripts directory
            if (fixture != null)
            {
                try
                {
                    await fixture.DisposeAsync();
                }
                catch
                {
                    // Fallback cleanup in finally must not mask original test failure
                }
            }

            // 2. Delete temporary scripts directory AFTER fixture disposal
            try
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, true);
                }
            }
            catch
            {
                // Best effort directory cleanup
            }
        }
    }

    [Fact]
    public async Task Fixture_Cleanup_DoesNotDropOtherDatabases()
    {
        AssertInfrastructureAvailable();

        var otherDbName = $"DatingWeb_Test_Other_{Guid.NewGuid():N}";
        SqlServerDatabaseFixture? fixture = null;
        var runner = new SqlMigrationRunner();

        try
        {
            // Validate allowlist for otherDbName before creating
            SqlMigrationRunner.ValidateTargetDatabaseName(otherDbName);

            // 1. Create a separate test database on master
            await using (var conn = new SqlConnection(_masterConnectionString))
            {
                await conn.OpenAsync();
                await using var cmd = new SqlCommand($"CREATE DATABASE [{otherDbName}];", conn);
                await cmd.ExecuteNonQueryAsync();
            }

            // Verify otherDb exists
            await using (var conn = new SqlConnection(_masterConnectionString))
            {
                await conn.OpenAsync();
                await using var cmd = new SqlCommand($"SELECT DB_ID(N'{otherDbName}')", conn);
                var dbId = await cmd.ExecuteScalarAsync();
                Assert.True(dbId != null && dbId != DBNull.Value);
            }

            // 2. Run and dispose a fixture with its own database
            fixture = CreateFixture();
            await fixture.InitializeAsync();
            fixture.AssertAvailable();
            var fixtureDb = fixture.DatabaseName;

            await fixture.DisposeAsync();

            // 3. Assert fixtureDb was dropped, but otherDb still exists intact!
            await using (var conn = new SqlConnection(_masterConnectionString))
            {
                await conn.OpenAsync();

                await using var cmdFixture = new SqlCommand($"SELECT DB_ID(N'{fixtureDb}')", conn);
                var fixtureDbId = await cmdFixture.ExecuteScalarAsync();
                Assert.True(fixtureDbId == null || fixtureDbId == DBNull.Value, $"Fixture DB {fixtureDb} must be dropped.");

                await using var cmdOther = new SqlCommand($"SELECT DB_ID(N'{otherDbName}')", conn);
                var otherDbId = await cmdOther.ExecuteScalarAsync();
                Assert.True(otherDbId != null && otherDbId != DBNull.Value, "Other database must NOT be dropped by fixture cleanup.");
            }
        }
        finally
        {
            // 1. Cleanup fixture if not already disposed
            if (fixture != null)
            {
                try
                {
                    await fixture.DisposeAsync();
                }
                catch
                {
                    // Fallback cleanup
                }
            }

            // 2. Independent cleanup of otherDb
            try
            {
                SqlMigrationRunner.ValidateTargetDatabaseName(otherDbName);
                await runner.DropDatabaseAsync(_masterConnectionString, otherDbName);
            }
            catch
            {
                // Best effort cleanup of otherDb
            }
        }
    }

    [Fact]
    public async Task Fixture_ExceptionThrownBeforeDispose_FinallyBlockStillDropsDatabase()
    {
        AssertInfrastructureAvailable();

        SqlServerDatabaseFixture? fixture = null;
        string? dbName = null;

        try
        {
            try
            {
                fixture = CreateFixture();
                await fixture.InitializeAsync();
                fixture.AssertAvailable();
                dbName = fixture.DatabaseName;

                // Simulate an assertion or unexpected error occurring BEFORE the verification dispose line
                throw new InvalidOperationException("Simulated unexpected test failure before normal dispose");
            }
            finally
            {
                if (fixture != null)
                {
                    await fixture.DisposeAsync();
                }
            }
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("Simulated unexpected test failure"))
        {
            // Expected simulated exception was caught
        }

        // Verify that despite the exception thrown, the database was cleaned up by the finally block!
        Assert.NotNull(dbName);
        await using (var conn = new SqlConnection(_masterConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = new SqlCommand($"SELECT DB_ID(N'{dbName}')", conn);
            var dbId = await cmd.ExecuteScalarAsync();
            Assert.True(dbId == null || dbId == DBNull.Value, $"Database {dbName} should be dropped by finally block when an exception occurred.");
        }
    }

    [Fact]
    public async Task Fixture_RepeatedDisposeAsync_IsSafeAndIdempotent()
    {
        AssertInfrastructureAvailable();

        SqlServerDatabaseFixture? fixture = null;
        try
        {
            fixture = CreateFixture();
            await fixture.InitializeAsync();
            fixture.AssertAvailable();

            var dbName = fixture.DatabaseName;

            // Call DisposeAsync 1st time
            await fixture.DisposeAsync();

            // Call DisposeAsync 2nd time - must be idempotent and not throw
            var ex = await Record.ExceptionAsync(async () => await fixture.DisposeAsync());
            Assert.Null(ex);

            // Call DisposeAsync 3rd time - still safe
            var ex3 = await Record.ExceptionAsync(async () => await fixture.DisposeAsync());
            Assert.Null(ex3);

            // Verify DB is dropped
            await using (var conn = new SqlConnection(_masterConnectionString))
            {
                await conn.OpenAsync();
                await using var cmd = new SqlCommand($"SELECT DB_ID(N'{dbName}')", conn);
                var dbId = await cmd.ExecuteScalarAsync();
                Assert.True(dbId == null || dbId == DBNull.Value, $"Database {dbName} should be dropped after repeated DisposeAsync.");
            }
        }
        finally
        {
            if (fixture != null)
            {
                await fixture.DisposeAsync();
            }
        }
    }

    [Fact]
    public async Task InfrastructureResolver_UnreachableConnection_FailsWithClearMessageAndNoFallback()
    {
        // Explicitly supply an unreachable connection string
        var unreachableConn = "Server=127.0.0.1,65530;Database=master;Connection Timeout=1;";
        var result = await SqlServerInfrastructureResolver.ResolveAsync(unreachableConn);

        Assert.False(result.IsSuccess, "Unreachable connection must not succeed.");
        Assert.NotNull(result.ErrorMessage);
        Assert.Contains("SQL Server connection is not reachable", result.ErrorMessage);
        Assert.Null(result.Container);
    }
}
