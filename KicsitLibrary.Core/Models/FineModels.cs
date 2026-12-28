using System;
using KicsitLibrary.Core.Enums;

namespace KicsitLibrary.Core.Models
{
    public sealed class FineFilter
    {
        public string? SearchText { get; set; }
        public string? Department { get; set; }
        public DateTime? FromDate { get; set; }
        public DateTime? ToDate { get; set; }
        public string? FinancialYear { get; set; }
        public FineStatus? Status { get; set; }
        public MaterialType? MaterialType { get; set; }
        public bool OutstandingOnly { get; set; }
    }

    public sealed class FineListItem
    {
        public int FineId { get; init; }
        public string FineNumber { get; init; } = string.Empty;
        public MemberType MemberType { get; init; }
        public int MemberId { get; init; }
        public string MemberName { get; init; } = string.Empty;
        public string MemberNumber { get; init; } = string.Empty;
        public string Department { get; init; } = string.Empty;
        public string AccessionNumber { get; init; } = string.Empty;
        public string MaterialTitle { get; init; } = string.Empty;
        public MaterialType MaterialType { get; init; }
        public string FineType { get; init; } = string.Empty;
        public DateTime CreatedAt { get; init; }
        public DateTime IssueDate { get; init; }
        public DateTime DueDate { get; init; }
        public DateTime? ReturnDate { get; init; }
        public int DaysOverdue { get; init; }
        public decimal FineAmount { get; init; }
        public decimal PaidAmount { get; init; }
        public decimal WaivedAmount { get; init; }
        public decimal RemainingAmount { get; init; }
        public FineStatus Status { get; init; }
        public string NotificationStatus { get; init; } = "Not sent";
        public bool IsOutstanding => RemainingAmount > 0;
    }

    public sealed class FineSummary
    {
        public decimal TotalFines { get; init; }
        public decimal UnpaidFines { get; init; }
        public decimal PaidFines { get; init; }
        public decimal WaivedFines { get; init; }
        public decimal CollectedToday { get; init; }
        public int MembersWithOutstandingFines { get; init; }
    }

    public sealed class FineReceipt
    {
        public string ReceiptNumber { get; init; } = string.Empty;
        public string FineNumber { get; init; } = string.Empty;
        public string MemberName { get; init; } = string.Empty;
        public string MemberNumber { get; init; } = string.Empty;
        public string AccessionNumber { get; init; } = string.Empty;
        public string MaterialTitle { get; init; } = string.Empty;
        public decimal FineAmount { get; init; }
        public decimal AmountPaid { get; init; }
        public decimal BalanceAfterPayment { get; init; }
        public DateTime PaidAt { get; init; }
        public string CollectedBy { get; init; } = string.Empty;
    }

    public sealed class FineOperationResult
    {
        public bool Succeeded { get; init; }
        public string Message { get; init; } = string.Empty;
        public FineReceipt? Receipt { get; init; }
    }
}
