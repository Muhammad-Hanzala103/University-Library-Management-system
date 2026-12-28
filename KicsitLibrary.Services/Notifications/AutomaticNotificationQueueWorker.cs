using System;
using System.Threading;
using System.Threading.Tasks;
using KicsitLibrary.Core.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace KicsitLibrary.Services.Notifications
{
    /// <summary>
    /// Delivers queued email records and the SMS queue once the database is ready.
    /// </summary>
    public class AutomaticNotificationQueueWorker : BackgroundService
    {
        private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

        private readonly IServiceScopeFactory _scopeFactory;
        private readonly OverdueSchedulerStartupSignal _startupSignal;
        private readonly ILogger<AutomaticNotificationQueueWorker> _logger;

        public AutomaticNotificationQueueWorker(
            IServiceScopeFactory scopeFactory,
            OverdueSchedulerStartupSignal startupSignal,
            ILogger<AutomaticNotificationQueueWorker> logger)
        {
            _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
            _startupSignal = startupSignal ?? throw new ArgumentNullException(nameof(startupSignal));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                await _startupSignal.WaitAsync(stoppingToken);
                while (!stoppingToken.IsCancellationRequested)
                {
                    await RunOnceAsync(stoppingToken);
                    await Task.Delay(Interval, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Normal application shutdown.
            }
        }

        private async Task RunOnceAsync(CancellationToken stoppingToken)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var result = await scope.ServiceProvider
                    .GetRequiredService<INotificationService>()
                    .ProcessAutomaticDeliveryAsync(stoppingToken);
                if (result.ProcessedCount > 0)
                {
                    _logger.LogInformation("Automatic email delivery: {Summary}", result.Message);
                }

                await scope.ServiceProvider
                    .GetRequiredService<IAutomaticNotificationQueueService>()
                    .ProcessQueueAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Automatic notification delivery failed; it will be tried again.");
            }
        }
    }
}
