using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;

namespace DatingWeb.IntegrationTests.Fixtures;

public interface ISqlTestContainer : IAsyncDisposable
{
    Task StartAsync(CancellationToken cancellationToken = default);
    string GetConnectionString();
}

internal sealed class RealTestcontainersMsSqlContainer : ISqlTestContainer
{
    private readonly MsSqlContainer _container;

    public RealTestcontainersMsSqlContainer(MsSqlContainer container)
    {
        _container = container ?? throw new ArgumentNullException(nameof(container));
    }

    public Task StartAsync(CancellationToken cancellationToken = default)
        => _container.StartAsync(cancellationToken);

    public string GetConnectionString()
        => _container.GetConnectionString();

    public ValueTask DisposeAsync()
        => _container.DisposeAsync();
}

public sealed class SqlServerInfrastructureResult
{
    public bool IsSuccess { get; }
    public string MasterConnectionString { get; }
    public IAsyncDisposable? Container { get; }
    public string? ErrorMessage { get; }

    private SqlServerInfrastructureResult(bool isSuccess, string masterConn, IAsyncDisposable? container, string? errorMessage)
    {
        IsSuccess = isSuccess;
        MasterConnectionString = masterConn;
        Container = container;
        ErrorMessage = errorMessage;
    }

    public static SqlServerInfrastructureResult Success(string masterConn, IAsyncDisposable? container = null)
        => new(true, masterConn, container, null);

    public static SqlServerInfrastructureResult Failure(string errorMessage)
        => new(false, string.Empty, null, errorMessage);
}

public static class SqlServerInfrastructureResolver
{
    public static async Task<SqlServerInfrastructureResult> ResolveAsync(
        string? explicitConnectionString = null,
        Func<ISqlTestContainer>? customContainerFactory = null)
    {
        // If a test explicitly supplies a container factory (test double), bypass env checks and test container lifecycle directly
        if (customContainerFactory != null)
        {
            return await ResolveWithContainerFactoryAsync(customContainerFactory);
        }

        // 1. If explicit connection string was provided (e.g. from observation host or custom test setup):
        if (!string.IsNullOrWhiteSpace(explicitConnectionString))
        {
            try
            {
                await using var testConn = new SqlConnection(explicitConnectionString);
                await testConn.OpenAsync();
                return SqlServerInfrastructureResult.Success(explicitConnectionString);
            }
            catch (Exception ex)
            {
                return SqlServerInfrastructureResult.Failure($"SQL Server connection is not reachable: {ex.Message}");
            }
        }

        // 2. If TEST_SQL_CONNECTION_STRING is provided via environment:
        var envConn = Environment.GetEnvironmentVariable("TEST_SQL_CONNECTION_STRING");
        if (!string.IsNullOrWhiteSpace(envConn))
        {
            try
            {
                await using var testConn = new SqlConnection(envConn);
                await testConn.OpenAsync();
                return SqlServerInfrastructureResult.Success(envConn);
            }
            catch (Exception ex)
            {
                return SqlServerInfrastructureResult.Failure($"SQL Server at TEST_SQL_CONNECTION_STRING is not reachable: {ex.Message}");
            }
        }

        // 3. When TEST_SQL_CONNECTION_STRING is not provided:
        // Attempt to spin up Testcontainers SQL Server container.
        // Do NOT silently fallback to localhost or DefaultConnection.
        return await ResolveWithContainerFactoryAsync(() =>
            new RealTestcontainersMsSqlContainer(
                new MsSqlBuilder()
                    .WithImage("mcr.microsoft.com/mssql/server:2022-latest")
                    .Build()));
    }

    private static async Task<SqlServerInfrastructureResult> ResolveWithContainerFactoryAsync(Func<ISqlTestContainer> containerFactory)
    {
        ISqlTestContainer? container = null;
        try
        {
            container = containerFactory();
            await container.StartAsync();
            var connStr = container.GetConnectionString();
            return SqlServerInfrastructureResult.Success(connStr, container);
        }
        catch (Exception ex)
        {
            if (container != null)
            {
                try
                {
                    await container.DisposeAsync();
                }
                catch
                {
                    // Best effort cleanup: never suppress or overwrite startup exception
                }
            }

            return SqlServerInfrastructureResult.Failure(
                $"TEST_SQL_CONNECTION_STRING was not provided, and Testcontainers could not start: {ex.Message}");
        }
    }
}
