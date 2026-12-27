using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace KicsitLibrary.Core.Interfaces
{
    public enum MaintenanceJob
    {
        ReservationQueue,
        FineReminders
    }

    public sealed class MaintenanceStatus
    {
        public MaintenanceJob Job { get; init; }
        public string Name { get; init; } = string.Empty;
        public bool IsEnabled { get; init; }
        public TimeSpan Interval { get; init; }
        public DateTime? LastRunAt { get; init; }
        public DateTime? NextRunAt { get; init; }
        public string LastMessage { get; init; } = string.Empty;
    }

    /// <summary>Background work that also can be started by hand from Settings.</summary>
    public interface IMaintenanceService
    {
        Task<IReadOnlyList<MaintenanceStatus>> GetStatusAsync(CancellationToken cancellationToken = default);

        /// <summary>Runs the job now and returns a summary of what was done.</summary>
        Task<string> RunAsync(MaintenanceJob job, CancellationToken cancellationToken = default);

        /// <summary>Runs the job only when it is enabled and its interval has passed.</summary>
        Task<string?> RunIfDueAsync(MaintenanceJob job, CancellationToken cancellationToken = default);
    }
}
