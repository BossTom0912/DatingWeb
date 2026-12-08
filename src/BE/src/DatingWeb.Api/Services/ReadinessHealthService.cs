using System.Globalization;
using DatingWeb.Api.Options;
using DatingWeb.Application.Files;
using DatingWeb.Contracts.Common;
using DatingWeb.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DatingWeb.Api.Services;

public interface IReadinessHealthService
{
    Task<(bool IsReady, ReadinessHealthResponse Payload)> CheckReadinessAsync(CancellationToken cancellationToken);
}

public sealed class ReadinessHealthService : IReadinessHealthService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly FileStorageOptions _fileStorageOptions;
    private readonly ReadinessHealthOptions _readinessOptions;
    private readonly IHostEnvironment _hostEnvironment;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ReadinessHealthService> _logger;

    public ReadinessHealthService(
        IServiceScopeFactory scopeFactory,
        IOptions<FileStorageOptions> fileStorageOptions,
        IOptions<ReadinessHealthOptions> readinessOptions,
        IHostEnvironment hostEnvironment,
        TimeProvider timeProvider,
        ILogger<ReadinessHealthService> logger)
    {
        _scopeFactory = scopeFactory;
        _fileStorageOptions = fileStorageOptions.Value;
        _readinessOptions = readinessOptions.Value;
        _hostEnvironment = hostEnvironment;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<(bool IsReady, ReadinessHealthResponse Payload)> CheckReadinessAsync(
        CancellationToken cancellationToken)
    {
        var dbTask = CheckDatabaseAsync(cancellationToken);
        var storageTask = CheckFileStorageAsync(cancellationToken);

        await Task.WhenAll(dbTask, storageTask);

        var dbHealthy = await dbTask;
        var storageHealthy = await storageTask;
        var isReady = dbHealthy && storageHealthy;

        var checks = new ReadinessHealthCheckItem[]
        {
            new(
                ReadinessCheckNames.Database,
                dbHealthy ? ReadinessHealthStatuses.Healthy : ReadinessHealthStatuses.Unhealthy),
            new(
                ReadinessCheckNames.FileStorage,
                storageHealthy ? ReadinessHealthStatuses.Healthy : ReadinessHealthStatuses.Unhealthy)
        };

        var payload = new ReadinessHealthResponse(
            isReady ? ReadinessHealthStatuses.Ready : ReadinessHealthStatuses.Unhealthy,
            _timeProvider.GetUtcNow(),
            checks);

        return (isReady, payload);
    }

    private async Task<bool> CheckDatabaseAsync(CancellationToken cancellationToken)
    {
        var timeoutSeconds = Math.Clamp(_readinessOptions.DatabaseTimeoutSeconds, 1, 30);
        var timeout = TimeSpan.FromSeconds(timeoutSeconds);

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linkedCts.CancelAfter(timeout);

        try
        {
            return await ProbeDatabaseCoreAsync(linkedCts.Token, timeoutSeconds)
                .WaitAsync(timeout, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Do not log or return connection strings, server hostnames, or credentials.
            _logger.LogWarning("Readiness check failed for {CheckName}.", ReadinessCheckNames.Database);
            return false;
        }
    }

    private async Task<bool> ProbeDatabaseCoreAsync(CancellationToken probeToken, int timeoutSeconds)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DatingWebDbContext>();

        if (!dbContext.Database.IsRelational())
        {
            return await dbContext.Database.CanConnectAsync(probeToken);
        }

        var rawConnectionString = dbContext.Database.GetConnectionString();
        if (string.IsNullOrWhiteSpace(rawConnectionString))
        {
            return false;
        }

        var sqlBuilder = new SqlConnectionStringBuilder(rawConnectionString)
        {
            ConnectRetryCount = 0
        };

        if (sqlBuilder.ConnectTimeout <= 0 || sqlBuilder.ConnectTimeout > timeoutSeconds)
        {
            sqlBuilder.ConnectTimeout = timeoutSeconds;
        }

        await using var connection = new SqlConnection(sqlBuilder.ConnectionString);
        await connection.OpenAsync(probeToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1;";
        command.CommandTimeout = timeoutSeconds;

        var scalar = await command.ExecuteScalarAsync(probeToken);
        return scalar is not null && Convert.ToInt32(scalar, CultureInfo.InvariantCulture) == 1;
    }

    private async Task<bool> CheckFileStorageAsync(CancellationToken cancellationToken)
    {
        try
        {
            var configuredRoot = _fileStorageOptions.LocalRootPath;
            if (string.IsNullOrWhiteSpace(configuredRoot))
            {
                _logger.LogWarning("Readiness check failed for {CheckName}: root path is not configured.", ReadinessCheckNames.FileStorage);
                return false;
            }

            var contentRoot = !string.IsNullOrWhiteSpace(_hostEnvironment.ContentRootPath)
                ? _hostEnvironment.ContentRootPath
                : AppContext.BaseDirectory;

            var candidateRoot = Path.IsPathRooted(configuredRoot)
                ? configuredRoot
                : Path.Combine(contentRoot, configuredRoot);

            var resolvedRoot = Path.GetFullPath(candidateRoot);
            if (!Directory.Exists(resolvedRoot))
            {
                _logger.LogWarning("Readiness check failed for {CheckName}: target directory is unavailable.", ReadinessCheckNames.FileStorage);
                return false;
            }

            var probeFilePath = Path.Combine(resolvedRoot, $".health-probe-{Guid.NewGuid():N}.tmp");
            try
            {
                await using (var stream = new FileStream(
                    probeFilePath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 16,
                    useAsync: true))
                {
                    ReadOnlyMemory<byte> probeBytes = new byte[] { 0x4F, 0x4B };
                    await stream.WriteAsync(probeBytes, cancellationToken);
                    await stream.FlushAsync(cancellationToken);
                }

                File.Delete(probeFilePath);
                return !File.Exists(probeFilePath);
            }
            finally
            {
                try
                {
                    if (File.Exists(probeFilePath))
                    {
                        File.Delete(probeFilePath);
                    }
                }
                catch
                {
                    // Best-effort probe cleanup
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Do not log or return full server paths or exception traces to callers.
            _logger.LogWarning("Readiness check failed for {CheckName}.", ReadinessCheckNames.FileStorage);
            return false;
        }
    }
}
