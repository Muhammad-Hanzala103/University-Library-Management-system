using System;

namespace KicsitLibrary.Core.Entities
{
    /// <summary>
    /// One recorded payment against a fine. Receipts are always printed from these rows.
    /// </summary>
    public class FinePayment : EntityBase
    {
        public string ReceiptNumber { get; set; } = string.Empty;

        public int FineId { get; set; }
        public virtual Fine Fine { get; set; } = null!;

        public decimal Amount { get; set; }
        public decimal BalanceAfterPayment { get; set; }
        public DateTime PaidAt { get; set; } = DateTime.UtcNow;

        public int CollectedByUserId { get; set; }
        public string? Remarks { get; set; }
    }
}
