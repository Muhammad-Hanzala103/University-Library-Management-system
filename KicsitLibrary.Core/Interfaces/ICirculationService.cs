using System.Collections.Generic;
using System.Threading.Tasks;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;

namespace KicsitLibrary.Core.Interfaces
{
    public interface ICirculationService
    {
        // Transitions
        /// <summary>Without a due date the loan period of the member type is used.</summary>
        Task<IssueRecord> IssueBookAsync(string accessionNumber, int memberId, MemberType memberType, int issuedByUserId, DateTime? dueDate = null);
        Task<ReceiveRecord> ReceiveBookAsync(string accessionNumber, string condition, decimal collectedAmount, string? waiverReason, string? remarks, int receivedByUserId);
        /// <summary>Starts a new loan period today. Throws with the reason when the loan cannot be renewed.</summary>
        Task<IssueRecord> RenewBookAsync(int issueRecordId, int renewedByUserId);
        Task<int> GetMaximumRenewalsAsync();

        // Validation and eligibility
        Task<(int CurrentIssuedCount, int MaxAllowedLimit, decimal PendingFinesTotal, bool HasActiveOverdue, string EligibilityMessage)> CheckMemberEligibilityAsync(int memberId, MemberType memberType);
        Task<BookCopy?> GetCopyDetailsForCirculationAsync(string accessionNumber);

        /// <summary>Returns null when the member may take this copy, otherwise the reason it is blocked.</summary>
        Task<string?> GetCopyBlockReasonAsync(BookCopy copy, int? memberId, MemberType memberType);
        Task<object?> GetMemberDetailsAsync(string identifier, MemberType type);
        Task<IEnumerable<IssueRecord>> GetActiveIssuesByMemberAsync(int memberId, MemberType memberType);
        Task<IssueRecord?> GetActiveIssueAsync(string accessionNumber);
        Task<int> GetWaitingReservationCountAsync(int bookMasterId);

        // Policy values shown to staff
        Task<int> GetIssueDaysAsync(MemberType memberType);
        Task<decimal> GetReplacementSurchargeAsync();
    }
}
