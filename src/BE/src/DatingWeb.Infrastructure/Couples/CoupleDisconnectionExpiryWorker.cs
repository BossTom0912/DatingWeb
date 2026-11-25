using DatingWeb.Application.Couples;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DatingWeb.Infrastructure.Couples;

public sealed class CoupleDisconnectionExpiryWorker : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<CoupleDisconnectionExpiryWorker> _logger;
    private readonly TimeSpan _interval;

    public CoupleDisconnectionExpiryWorker(
        IServiceProvider serviceProvider,
        ILogger<CoupleDisconnectionExpiryWorker> logger)
        : this(serviceProvider, logger, TimeSpan.FromMinutes(5))
    {
    }

    public CoupleDisconnectionExpiryWorker(
        IServiceProvider serviceProvider,
        ILogger<CoupleDisconnectionExpiryWorker> logger,
        TimeSpan interval)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
        _interval = interval;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("CoupleDisconnectionExpiryWorker started with interval {Interval}.", _interval);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _serviceProvider.CreateScope();
                var processor = scope.ServiceProvider.GetRequiredService<ICoupleDisconnectionExpiryProcessor>();
                var expiredCount = await processor.ProcessExpiredRequestsAsync(stoppingToken);
                if (expiredCount > 0)
                {
                    _logger.LogInformation("CoupleDisconnectionExpiryWorker processed {Count} expired requests.", expiredCount);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error occurred during couple disconnection expiry processing.");
            }

            try
            {
                await Task.Delay(_interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        _logger.LogInformation("CoupleDisconnectionExpiryWorker stopped.");
    }
}
