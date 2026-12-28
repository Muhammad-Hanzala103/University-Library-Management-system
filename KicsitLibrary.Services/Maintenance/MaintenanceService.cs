using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Data;
using Microsoft.EntityFrameworkCore;

namespace KicsitLibrary.Services.Maintenance
{
    public sealed class MaintenanceService(
        KicsitLibraryDbContext context,
        IReservationService reservationService,
        IFineService fineService,
        IActivityLogService activityLogService) : IMaintenanceService
    {
        private sealed record JobDefinition(
            string Name,
            string EnabledKey,
            bool EnabledByDefault,
            string IntervalKey,
            int DefaultInterval,
            bool IsIntervalInHours,
            string LastRunKey,
            string LastMessageKey);

        private static readonly IReadOnlyDictionary<MaintenanceJob, JobDefinition> Jobs =
            new Dictionary<MaintenanceJob, JobDefinition>
            {
                [MaintenanceJob.ReservationQueue] = new(
                    "Reservation worker",
                    "ReservationWorkerEnabled",
                    true,
                    "ReservationWorkerIntervalMinutes",
                    15,
                    false,
                    "ReservationWorkerLastRunAt",
                    "ReservationWorkerLastMessage"),
                [MaintenanceJob.FineReminders] = new(
                    "Fine reminder worker",
                    "FineReminderWorkerEnabled",
                    false,
                    "FineReminderIntervalHours",
                    24,
                    true,
                    "FineReminderLastRunAt",
                    "FineReminderLastMessage")
            };

        public async Task<IReadOnlyList<MaintenanceStatus>> GetStatusAsync(CancellationToken cancellationToken = default)
        {
            var result = new List<MaintenanceStatus>();
            foreach (var job in Jobs.Keys)
            {
                result.Add(await ReadStatusAsync(job, cancellationToken));
            }

            return result;
        }

        public async Task<string?> RunIfDueAsync(MaintenanceJob job, CancellationToken cancellationToken = default)
        {
            var status = await ReadStatusAsync(job, cancellationToken);
            return status.IsEnabled && (status.NextRunAt == null || status.NextRunAt <= DateTime.Now)
                ? await RunAsync(job, cancellationToken)
                : null;
        }

        public async Task<string> RunAsync(MaintenanceJob job, CancellationToken cancellationToken = default)
        {
            var definition = Jobs[job];
            string message;
            try
            {
                message = job switch
                {
                    MaintenanceJob.ReservationQueue => await RunReservationQueueAsync(cancellationToken),
                    MaintenanceJob.FineReminders => await RunFineRemindersAsync(cancellationToken),
                    _ => throw new ArgumentOutOfRangeException(nameof(job))
                };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await SaveResultAsync(definition, $"Failed: {ex.Message}");
                throw;
            }

            await SaveResultAsync(definition, message);
            return message;
        }

        private async Task<string> RunReservationQueueAsync(CancellationToken cancellationToken)
        {
            var expired = await reservationService.ExpireOldReservationsAsync(cancellationToken: cancellationToken);
            var held = await reservationService.ProcessQueuesAsync(cancellationToken);
            var message = $"Expired {expired} reservation(s) and set aside {held} copy(ies) for waiting members.";
            if (expired + held > 0)
            {
                await activityLogService.LogActivityAsync("Reservation Worker", message);
            }

            return message;
        }

        private async Task<string> RunFineRemindersAsync(CancellationToken cancellationToken)
        {
            var created = await fineService.CreateDueRemindersAsync(cancellationToken);
            var message = $"Queued {created} fine reminder(s).";
            if (created > 0)
            {
                await activityLogService.LogActivityAsync("Fine Reminder Worker", message);
            }

            return message;
        }

        private async Task<MaintenanceStatus> ReadStatusAsync(MaintenanceJob job, CancellationToken cancellationToken)
        {
            var definition = Jobs[job];
            string[] keys = [definition.EnabledKey, definition.IntervalKey, definition.LastRunKey, definition.LastMessageKey];
            var values = await context.SystemSettings.AsNoTracking()
                .Where(setting => keys.Contains(setting.Key))
                .ToDictionaryAsync(setting => setting.Key, setting => setting.Value, cancellationToken);
            var isEnabled = bool.TryParse(values.GetValueOrDefault(definition.EnabledKey), out var enabled)
                ? enabled
                : definition.EnabledByDefault;
            var amount = int.TryParse(values.GetValueOrDefault(definition.IntervalKey), out var parsed) && parsed > 0
                ? parsed
                : definition.DefaultInterval;
            var interval = definition.IsIntervalInHours ? TimeSpan.FromHours(amount) : TimeSpan.FromMinutes(amount);
            DateTime? lastRun = DateTime.TryParse(
                values.GetValueOrDefault(definition.LastRunKey),
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var last)
                ? last.ToLocalTime()
                : null;
            return new MaintenanceStatus
            {
                Job = job,
                Name = definition.Name,
                IsEnabled = isEnabled,
                Interval = interval,
                LastRunAt = lastRun,
                NextRunAt = isEnabled ? lastRun?.Add(interval) : null,
                LastMessage = values.GetValueOrDefault(definition.LastMessageKey, string.Empty)
            };
        }

        private async Task SaveResultAsync(JobDefinition definition, string message)
        {
            await SaveAsync(definition.LastRunKey, DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            await SaveAsync(definition.LastMessageKey, message);
            await context.SaveChangesAsync(CancellationToken.None);
        }

        private async Task SaveAsync(string key, string value)
        {
            var setting = await context.SystemSettings.FirstOrDefaultAsync(item => item.Key == key);
            if (setting == null)
            {
                setting = new SystemSettings { Key = key, Group = "Scheduler", Description = "Background worker status" };
                context.SystemSettings.Add(setting);
            }

            setting.Value = value;
        }
    }
}
