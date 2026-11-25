using DatingWeb.IntegrationTests.Fixtures;
using Xunit;

namespace DatingWeb.IntegrationTests;

public class SqlServerContainerLifecycleTests
{
    private sealed class MockSqlTestContainer : ISqlTestContainer
    {
        public bool StartShouldThrow { get; set; }
        public string StartErrorMessage { get; set; } = "Simulated container startup error";

        public bool DisposeShouldThrow { get; set; }
        public string DisposeErrorMessage { get; set; } = "Simulated container cleanup error";

        public bool GetConnectionStringShouldThrow { get; set; }
        public string GetConnectionStringErrorMessage { get; set; } = "Simulated connection string extraction error";

        public int StartCallCount { get; private set; }
        public int DisposeCallCount { get; private set; }
        public bool IsDisposed => DisposeCallCount > 0;

        public string ConnectionString { get; set; } = "Server=127.0.0.1,14333;Database=master;TrustServerCertificate=True;";

        public Task StartAsync(CancellationToken cancellationToken = default)
        {
            StartCallCount++;
            if (StartShouldThrow)
            {
                throw new InvalidOperationException(StartErrorMessage);
            }
            return Task.CompletedTask;
        }

        public string GetConnectionString()
        {
            if (GetConnectionStringShouldThrow)
            {
                throw new InvalidOperationException(GetConnectionStringErrorMessage);
            }
            return ConnectionString;
        }

        public ValueTask DisposeAsync()
        {
            DisposeCallCount++;
            if (DisposeShouldThrow)
            {
                throw new InvalidOperationException(DisposeErrorMessage);
            }
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task Resolver_WhenStartupFailsAfterObjectCreation_CallsDisposeAndReturnsStartupError()
    {
        var mock = new MockSqlTestContainer
        {
            StartShouldThrow = true,
            StartErrorMessage = "Docker container failed to initialize in time"
        };

        var result = await SqlServerInfrastructureResolver.ResolveAsync(
            explicitConnectionString: null,
            customContainerFactory: () => mock);

        Assert.False(result.IsSuccess, "Result must be failure when startup throws.");
        Assert.Null(result.Container);
        Assert.NotNull(result.ErrorMessage);
        Assert.Contains("Docker container failed to initialize in time", result.ErrorMessage);
        Assert.Equal(1, mock.StartCallCount);
        Assert.Equal(1, mock.DisposeCallCount);
        Assert.True(mock.IsDisposed, "Container object must be disposed when startup fails.");
    }

    [Fact]
    public async Task Resolver_WhenStartupAndCleanupBothFail_PreservesOriginalStartupError()
    {
        var mock = new MockSqlTestContainer
        {
            StartShouldThrow = true,
            StartErrorMessage = "Port 1433 is already allocated",
            DisposeShouldThrow = true,
            DisposeErrorMessage = "Docker daemon socket connection refused during cleanup"
        };

        var result = await SqlServerInfrastructureResolver.ResolveAsync(
            explicitConnectionString: null,
            customContainerFactory: () => mock);

        Assert.False(result.IsSuccess);
        Assert.Null(result.Container);
        Assert.NotNull(result.ErrorMessage);
        Assert.Contains("Port 1433 is already allocated", result.ErrorMessage);
        Assert.DoesNotContain("Docker daemon socket connection refused", result.ErrorMessage);
        Assert.Equal(1, mock.StartCallCount);
        Assert.Equal(1, mock.DisposeCallCount);
    }

    [Fact]
    public async Task Resolver_WhenStartupSucceeds_TransfersOwnershipToCallerWithoutEarlyDispose()
    {
        var mock = new MockSqlTestContainer
        {
            ConnectionString = "Server=10.0.0.1,14333;Database=master;TrustServerCertificate=True;"
        };

        var result = await SqlServerInfrastructureResolver.ResolveAsync(
            explicitConnectionString: null,
            customContainerFactory: () => mock);

        Assert.True(result.IsSuccess);
        Assert.Equal(mock.ConnectionString, result.MasterConnectionString);
        Assert.NotNull(result.Container);
        Assert.Same(mock, result.Container);
        Assert.Equal(1, mock.StartCallCount);
        Assert.Equal(0, mock.DisposeCallCount); // Resolver must NOT dispose container on success!

        // Caller takes ownership and disposes it when done
        await result.Container.DisposeAsync();
        Assert.Equal(1, mock.DisposeCallCount);
    }

    [Fact]
    public async Task Resolver_WhenFactoryBuildFailsBeforeObjectCreation_ReturnsFailureWithoutCleanupError()
    {
        var result = await SqlServerInfrastructureResolver.ResolveAsync(
            explicitConnectionString: null,
            customContainerFactory: () => throw new InvalidOperationException("Docker image mcr.microsoft.com/mssql/server:2022-latest not found"));

        Assert.False(result.IsSuccess);
        Assert.Null(result.Container);
        Assert.NotNull(result.ErrorMessage);
        Assert.Contains("Docker image mcr.microsoft.com/mssql/server:2022-latest not found", result.ErrorMessage);
    }

    [Fact]
    public async Task Resolver_WhenGetConnectionStringFailsAfterStart_CallsDisposeAndReturnsError()
    {
        var mock = new MockSqlTestContainer
        {
            GetConnectionStringShouldThrow = true,
            GetConnectionStringErrorMessage = "Container terminated unexpectedly before connection string could be retrieved"
        };

        var result = await SqlServerInfrastructureResolver.ResolveAsync(
            explicitConnectionString: null,
            customContainerFactory: () => mock);

        Assert.False(result.IsSuccess);
        Assert.Null(result.Container);
        Assert.NotNull(result.ErrorMessage);
        Assert.Contains("Container terminated unexpectedly before connection string could be retrieved", result.ErrorMessage);
        Assert.Equal(1, mock.StartCallCount);
        Assert.Equal(1, mock.DisposeCallCount);
        Assert.True(mock.IsDisposed);
    }
}
