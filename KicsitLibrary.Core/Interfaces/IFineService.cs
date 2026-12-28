using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using KicsitLibrary.Core.Models;

namespace KicsitLibrary.Core.Interfaces
{
    public interface IFineService
    {
        Task<FineSummary> GetSummaryAsync(CancellationToken cancellationToken = default);
        Task<IReadOnlyList<FineListItem>> SearchAsync(FineFilter filter, CancellationToken cancellationToken = default);
        Task<FineOperationResult> CollectPaymentAsync(int fineId, decimal amount, string? remarks);
        Task<FineOperationResult> WaiveAsync(int fineId, decimal amount, string reason);

        /// <summary>Receipt for the most recent recorded payment, or null when nothing was paid.</summary>
        Task<FineReceipt?> GetLatestReceiptAsync(int fineId);

        Task<FineOperationResult> SendReminderAsync(int fineId);

        /// <summary>Queues at most one reminder per outstanding fine within the cooldown period.</summary>
        Task<int> CreateDueRemindersAsync(CancellationToken cancellationToken = default);
    }
}
