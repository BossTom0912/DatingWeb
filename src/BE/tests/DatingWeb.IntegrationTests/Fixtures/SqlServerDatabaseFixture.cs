using DatingWeb.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;
using Xunit;

namespace DatingWeb.IntegrationTests.Fixtures;

public sealed class SqlServerDatabaseFixture : IAsyncLifetime
{
    private IAsyncDisposable? _msSqlContainer;
    private string _masterConnectionString = string.Empty;
    private bool _ownsDatabaseForCleanup;

    public string DatabaseName { get; }
    public string ConnectionString { get; private set; } = string.Empty;
    public string MasterConnectionString => _masterConnectionString;
    public bool IsAvailable { get; private set; }
    public string? UnavailableReason { get; private set; }
    public bool OwnsDatabaseForCleanup => _ownsDatabaseForCleanup;

    public string? CustomScriptsPath { get; set; }

    public SqlServerDatabaseFixture()
    {
        DatabaseName = $"DatingWeb_Test_{Guid.NewGuid():N}";
    }

    internal SqlServerDatabaseFixture(string? customScriptsPath, string? existingMasterConnectionString = null) : this()
    {
        CustomScriptsPath = customScriptsPath;
        if (!string.IsNullOrWhiteSpace(existingMasterConnectionString))
        {
            _masterConnectionString = existingMasterConnectionString;
        }
    }

    public void AssertAvailable()
    {
        if (!IsAvailable)
        {
            Assert.Fail($"BLOCKED: {UnavailableReason}");
        }
    }

    public async Task InitializeAsync()
    {
        var infraResult = await SqlServerInfrastructureResolver.ResolveAsync(_masterConnectionString);
        if (!infraResult.IsSuccess)
        {
            IsAvailable = false;
            UnavailableReason = infraResult.ErrorMessage;
            return;
        }

        _masterConnectionString = infraResult.MasterConnectionString;
        _msSqlContainer = infraResult.Container;
        _ownsDatabaseForCleanup = true;

        var scriptsPath = CustomScriptsPath ?? FindScriptsRootPath();
        if (string.IsNullOrWhiteSpace(scriptsPath) || !Directory.Exists(scriptsPath))
        {
            IsAvailable = false;
            UnavailableReason = "Cannot find SQL scripts root directory 'docs/DB'.";
            return;
        }

        try
        {
            var runner = new SqlMigrationRunner();
            await runner.InitializeFreshDatabaseAsync(_masterConnectionString, DatabaseName, scriptsPath);

            var builder = new SqlConnectionStringBuilder(_masterConnectionString)
            {
                InitialCatalog = DatabaseName
            };
            ConnectionString = builder.ConnectionString;
            IsAvailable = true;
        }
        catch (Exception ex)
        {
            IsAvailable = false;
            UnavailableReason = $"Failed to initialize test database '{DatabaseName}': {ex.Message}";
        }
    }

    public async Task DisposeAsync()
    {
        // Cleanup test database regardless of whether IsAvailable is true or false
        // As long as this fixture was assigned ownership and master connection is available
        if (_ownsDatabaseForCleanup && !string.IsNullOrWhiteSpace(_masterConnectionString) && !string.IsNullOrWhiteSpace(DatabaseName))
        {
            try
            {
                SqlMigrationRunner.ValidateTargetDatabaseName(DatabaseName);
                var runner = new SqlMigrationRunner();
                await runner.DropDatabaseAsync(_masterConnectionString, DatabaseName);
                _ownsDatabaseForCleanup = false;
            }
            catch
            {
                // Best effort cleanup: never suppress or overwrite initialization failures
            }
        }

        if (_msSqlContainer != null)
        {
            try
            {
                var container = _msSqlContainer;
                _msSqlContainer = null;
                await container.DisposeAsync();
            }
            catch
            {
                // Best effort container cleanup
            }
        }
    }

    public static string FindScriptsRootPath()
    {
        var current = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(current))
        {
            var candidate = Path.Combine(current, "docs", "DB");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
            var parent = Directory.GetParent(current);
            if (parent == null) break;
            current = parent.FullName;
        }

        return string.Empty;
    }
}
