using System;
using System.Threading;
using System.Threading.Tasks;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Services.Notifications;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace KicsitLibrary.Services.Maintenance
{
    /// <summary>Checks once a minute whether a maintenance job is due.</summary>
    public sealed class MaintenanceBackgroundService(
        IServiceScopeFactory scopeFactory,
        OverdueSchedulerStartupSignal startupSignal,
        ILogger<MaintenanceBackgroundService> logger) : BackgroundService
    {
        private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(1);

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                await startupSignal.WaitAsync(stoppingToken);
                while (!stoppingToken.IsCancellationRequested)
                {
                    foreach (var job in Enum.GetValues<MaintenanceJob>())
                    {
                        await RunAsync(job, stoppingToken);
                    }

                    await Task.Delay(CheckInterval, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Normal application shutdown.
            }
        }

        private async Task RunAsync(MaintenanceJob job, CancellationToken stoppingToken)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var message = await scope.ServiceProvider
                    .GetRequiredService<IMaintenanceService>()
                    .RunIfDueAsync(job, stoppingToken);
                if (message != null)
                {
                    logger.LogInformation("{Job}: {Message}", job, message);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "{Job} failed; it will run again after its interval.", job);
            }
        }
    }
}
