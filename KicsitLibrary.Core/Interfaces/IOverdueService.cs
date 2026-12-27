using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Models;

namespace KicsitLibrary.Core.Interfaces
{
    public interface IOverdueService
    {
        Task<IReadOnlyList<OverdueItem>> GetOverdueItemsAsync(
            DateTime? localDate = null,
            CancellationToken cancellationToken = default);

        /// <summary>Only material that is still out. Much faster than the full list in a library with a long history.</summary>
        async Task<IReadOnlyList<OverdueItem>> GetOpenOverdueItemsAsync(CancellationToken cancellationToken = default) =>
            (await GetOverdueItemsAsync(null, cancellationToken)).Where(item => !item.IsReturned).ToList();

        Task<OverdueProcessingResult> ProcessOverdueNotificationsAsync(
            int? userId = null,
            CancellationToken cancellationToken = default);
        Task<OverdueProcessingResult> CreateReminderForIssueAsync(int issueRecordId, int? userId = null);
        Task<NotificationRecord?> GetLastReminderAsync(int issueRecordId);
        Task<NotificationEligibilityResult> CanCreateReminderAsync(int issueRecordId, DateTime? asOfUtc = null);
    }
}
