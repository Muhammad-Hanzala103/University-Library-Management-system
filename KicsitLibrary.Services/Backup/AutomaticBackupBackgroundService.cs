using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace KicsitLibrary.Services.Backup;

public sealed class AutomaticBackupBackgroundService(
    IAutomaticBackupSchedulerService schedulerService,
    AutomaticBackupStartupSignal startupSignal,
    ILogger<AutomaticBackupBackgroundService> logger) : BackgroundService
{
    private static readonly TimeSpan PollingInterval =
        TimeSpan.FromSeconds(30);

    internal static bool IsDue(AutomaticBackupStatus status, DateTime utcNow) =>
        status.LastRunAt is not { } lastRun ||
        utcNow - lastRun >= TimeSpan.FromHours(Math.Max(1, status.IntervalHours));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await startupSignal.WaitAsync(stoppingToken);
            var startupRunEvaluated = false;
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    var status = await schedulerService.GetSchedulerStatusAsync(
                        stoppingToken);
                    if (!startupRunEvaluated)
                    {
                        startupRunEvaluated = true;
                        if (status.Enabled && status.RunOnStartup)
                        {
                            await Task.Delay(
                                TimeSpan.FromSeconds(
                                    status.InitialDelaySeconds),
                                stoppingToken);
                            await schedulerService.RunScheduledBackupAsync(
                                stoppingToken);
                            continue;
                        }
                    }

                    // The interval counts from the last run, so closing the application every
                    // evening cannot postpone the backup forever.
                    await Task.Delay(PollingInterval, stoppingToken);
                    status = await schedulerService.GetSchedulerStatusAsync(
                        stoppingToken);
                    if (status.Enabled && IsDue(status, DateTime.UtcNow))
                    {
                        await schedulerService.RunScheduledBackupAsync(
                            stoppingToken);
                    }
                }
                catch (OperationCanceledException)
                    when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogError(
                        ex,
                        "The automatic backup scheduler iteration failed; it will retry.");
                    await Task.Delay(
                        PollingInterval,
                        stoppingToken);
                }
            }
        }
        catch (OperationCanceledException)
            when (stoppingToken.IsCancellationRequested)
        {
            // Normal application shutdown.
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "The automatic backup scheduler stopped unexpectedly.");
        }
    }
}
