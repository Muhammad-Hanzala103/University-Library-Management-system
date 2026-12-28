using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Helpers;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Data;
using KicsitLibrary.Services.Reservations;

namespace KicsitLibrary.Services.Circulation
{
    public class CirculationService : ICirculationService
    {
        private const string EligibleMessage = "Eligible";

        private readonly KicsitLibraryDbContext _context;
        private readonly IActivityLogService _logService;
        private readonly INotificationService? _notificationService;
        private readonly IPermissionService? _permissionService;
        private readonly ReservationQueueProcessor _queueProcessor;

        public CirculationService(
            KicsitLibraryDbContext context,
            IActivityLogService logService,
            INotificationService? notificationService = null,
            IPermissionService? permissionService = null)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _logService = logService ?? throw new ArgumentNullException(nameof(logService));
            _notificationService = notificationService;
            _permissionService = permissionService;
            _queueProcessor = new ReservationQueueProcessor(context, notificationService);
        }

        // ==========================================
        // VALIDATION & ELIGIBILITY
        // ==========================================
        public async Task<BookCopy?> GetCopyDetailsForCirculationAsync(string accessionNumber)
        {
            if (string.IsNullOrWhiteSpace(accessionNumber)) return null;
            var trimmed = accessionNumber.Trim().ToLowerInvariant();

            // A copy can carry an older sticker with its own barcode. The accession number wins if both exist.
            return await _context.BookCopies
                .Include(bc => bc.BookMaster).ThenInclude(bm => bm.Publisher)
                .Include(bc => bc.BookMaster).ThenInclude(bm => bm.BookAuthors).ThenInclude(ba => ba.Author)
                .Where(bc => bc.AccessionNumber.ToLower() == trimmed || bc.Barcode!.ToLower() == trimmed)
                .OrderByDescending(bc => bc.AccessionNumber.ToLower() == trimmed)
                .FirstOrDefaultAsync();
        }

        public async Task<object?> GetMemberDetailsAsync(string identifier, MemberType type)
        {
            if (string.IsNullOrWhiteSpace(identifier)) return null;
            var trimmed = identifier.Trim().ToLowerInvariant();

            // Visiting staff has no personnel number and is found by CNIC, typed with or without dashes.
            var cnic = LibraryValidator.DigitsOnly(trimmed).Length == 13 ? LibraryValidator.FormatCnic(trimmed) : null;
            if (type == MemberType.Student)
            {
                return await _context.Students
                    .AsNoTracking()
                    .Where(s => s.RegistrationNumber.ToLower() == trimmed || (cnic != null && s.CNIC == cnic))
                    .OrderByDescending(s => s.RegistrationNumber.ToLower() == trimmed)
                    .FirstOrDefaultAsync();
            }

            return await _context.FacultyStaff
                .AsNoTracking()
                .Where(fs => fs.PersonnelNumber.ToLower() == trimmed || (cnic != null && fs.CNIC == cnic))
                .OrderByDescending(fs => fs.PersonnelNumber.ToLower() == trimmed)
                .FirstOrDefaultAsync();
        }

        public async Task<IEnumerable<IssueRecord>> GetActiveIssuesByMemberAsync(int memberId, MemberType memberType)
        {
            return await ActiveIssues(memberId, memberType)
                .AsNoTracking()
                .Include(i => i.BookCopy)
                .ThenInclude(bc => bc.BookMaster)
                .OrderBy(i => i.ExpectedReturnDate)
                .ToListAsync();
        }

        public async Task<IssueRecord?> GetActiveIssueAsync(string accessionNumber)
        {
            if (string.IsNullOrWhiteSpace(accessionNumber)) return null;
            var trimmed = accessionNumber.Trim().ToLowerInvariant();
            return await _context.IssueRecords
                .AsNoTracking()
                .Include(ir => ir.BookCopy).ThenInclude(bc => bc.BookMaster)
                .Include(ir => ir.Student)
                .Include(ir => ir.FacultyStaff)
                .Where(ir => ir.ReceiveRecord == null &&
                             (ir.AccessionNumber.ToLower() == trimmed || ir.BookCopy.Barcode!.ToLower() == trimmed))
                .OrderByDescending(ir => ir.AccessionNumber.ToLower() == trimmed)
                .FirstOrDefaultAsync();
        }

        public async Task<int> GetWaitingReservationCountAsync(int bookMasterId) =>
            await _context.Reservations.CountAsync(r =>
                r.BookMasterId == bookMasterId && r.Status == ReservationStatus.Pending);

        public async Task<string?> GetCopyBlockReasonAsync(BookCopy copy, int? memberId, MemberType memberType)
        {
            ArgumentNullException.ThrowIfNull(copy);
            if (copy.AvailabilityStatus == BookStatus.Available)
            {
                return null;
            }

            if (copy.AvailabilityStatus != BookStatus.Reserved)
            {
                return $"Copy {copy.AccessionNumber} is not available. Status: {copy.AvailabilityStatus}.";
            }

            var holder = await _context.Reservations
                .AsNoTracking()
                .Include(r => r.Student)
                .Include(r => r.FacultyStaff)
                .FirstOrDefaultAsync(r =>
                    r.BookMasterId == copy.BookMasterId &&
                    r.AccessionNumber == copy.AccessionNumber &&
                    r.Status == ReservationStatus.Available);
            if (holder != null && memberId.HasValue && holder.MemberType == memberType &&
                (memberType == MemberType.Student ? holder.StudentId : holder.FacultyStaffId) == memberId)
            {
                return null;
            }

            var name = holder?.Student?.Name ?? holder?.FacultyStaff?.Name;
            return name == null
                ? $"Copy {copy.AccessionNumber} is not available. It is marked as reserved."
                : $"Copy {copy.AccessionNumber} is not available. It is being held for {name}.";
        }

        public async Task<(int CurrentIssuedCount, int MaxAllowedLimit, decimal PendingFinesTotal, bool HasActiveOverdue, string EligibilityMessage)> CheckMemberEligibilityAsync(int memberId, MemberType memberType)
        {
            bool isActive;
            bool isCleared;
            int maxAllowed;
            string? stateMessage = null;

            if (memberType == MemberType.Student)
            {
                var student = await _context.Students.AsNoTracking()
                    .Where(s => s.Id == memberId)
                    .FirstOrDefaultAsync();
                isActive = student?.AccountState == StudentStates.Active;
                stateMessage = student?.AccountState is StudentStates.Frozen or StudentStates.Left
                    ? $"This student is marked as {student.AccountStateText} and cannot borrow."
                    : null;
                isCleared = student?.ClearanceStatus == ClearanceStatus.Cleared;
                maxAllowed = await ReadIntAsync("StudentIssueLimit", 3);
            }
            else
            {
                var member = await _context.FacultyStaff.AsNoTracking()
                    .Where(fs => fs.Id == memberId)
                    .Select(fs => new { fs.ActiveStatus, fs.ClearanceStatus, fs.FacultyType })
                    .FirstOrDefaultAsync();
                isActive = member?.ActiveStatus ?? false;
                isCleared = member?.ClearanceStatus == ClearanceStatus.Cleared;
                maxAllowed = member?.FacultyType == FacultyType.Staff
                    ? await ReadIntAsync("StaffIssueLimit", 5)
                    : await ReadIntAsync("FacultyIssueLimit", 10);
            }

            var dueDates = await ActiveIssues(memberId, memberType)
                .AsNoTracking()
                .Select(ir => ir.ExpectedReturnDate)
                .ToListAsync();
            var now = DateTime.UtcNow;
            var hasOverdue = dueDates.Any(due => OverdueCalculator.CalculateOverdueDaysFromUtc(due, now) > 0);

            // SQLite cannot sum decimals, so the amounts are added in memory.
            var pendingFines = (await _context.Fines.AsNoTracking()
                .Where(f => (memberType == MemberType.Student ? f.StudentId : f.FacultyStaffId) == memberId &&
                            f.PaymentStatus != FineStatus.Paid && f.PaymentStatus != FineStatus.Waived)
                .Select(f => f.RemainingAmount)
                .ToListAsync()).Sum();

            var message = !isActive
                ? stateMessage ?? "Member account is deactivated or blocked."
                : isCleared
                    ? "Member has already been library cleared."
                    : hasOverdue
                        ? "Member has outstanding overdue books that must be returned first."
                        : pendingFines > 0
                            ? $"Member has unpaid fines (Rs. {pendingFines:N0}) that must be settled."
                            : dueDates.Count >= maxAllowed
                                ? $"Member has reached the maximum borrowing limit of {maxAllowed} books."
                                : EligibleMessage;
            return (dueDates.Count, maxAllowed, pendingFines, hasOverdue, message);
        }

        public Task<int> GetIssueDaysAsync(MemberType memberType) => memberType == MemberType.Student
            ? ReadIntAsync("DefaultIssueDays", 14)
            : ReadIntAsync("FacultyIssueDays", 30);

        public Task<decimal> GetReplacementSurchargeAsync() =>
            ReadDecimalAsync("LostDamageSurcharge", ReturnFineCalculator.DefaultSurcharge);

        // ==========================================
        // CIRCULATION TRANSITIONS
        // ==========================================
        public async Task<IssueRecord> IssueBookAsync(string accessionNumber, int memberId, MemberType memberType, int issuedByUserId, DateTime? dueDate = null)
        {
            await RequireAsync(Permissions.IssueBook);
            if (string.IsNullOrWhiteSpace(accessionNumber))
            {
                throw new ArgumentException("Accession number is required.");
            }

            var copy = await GetCopyDetailsForCirculationAsync(accessionNumber);
            if (copy == null)
            {
                throw new InvalidOperationException($"Book copy with Accession Number '{accessionNumber.Trim()}' does not exist.");
            }

            var blockReason = await GetCopyBlockReasonAsync(copy, memberId, memberType);
            if (blockReason != null)
            {
                throw new InvalidOperationException(blockReason);
            }

            var eligibility = await CheckMemberEligibilityAsync(memberId, memberType);
            if (eligibility.EligibilityMessage != EligibleMessage)
            {
                throw new InvalidOperationException($"Checkout Blocked: {eligibility.EligibilityMessage}");
            }

            var days = await GetIssueDaysAsync(memberType);
            if (dueDate.HasValue)
            {
                days = (dueDate.Value.Date - DateTime.Today).Days;
                if (days is < 0 or > 365)
                {
                    throw new ArgumentException("The due date must be between today and one year from today.");
                }
            }

            var now = DateTime.UtcNow;
            var issueRecord = new IssueRecord
            {
                AccessionNumber = copy.AccessionNumber,
                BookCopyId = copy.Id,
                MemberType = memberType,
                StudentId = memberType == MemberType.Student ? memberId : null,
                FacultyStaffId = memberType == MemberType.FacultyStaff ? memberId : null,
                IssueDate = now,
                ExpectedReturnDate = now.AddDays(days),
                FinePerDay = await ReadDecimalAsync("FinePerDay", 10),
                IssuedByUserId = issuedByUserId
            };

            copy.AvailabilityStatus = BookStatus.Issued;
            copy.CurrentHolderType = memberType.ToString();
            copy.CurrentHolderId = memberId;
            copy.LastIssuedDate = now;
            var freedCopy = await CompleteMemberReservationAsync(copy, memberId, memberType);

            _context.IssueRecords.Add(issueRecord);
            await _context.SaveChangesAsync();
            if (freedCopy != null)
            {
                await _queueProcessor.HoldForNextMemberAsync(freedCopy, issuedByUserId);
            }

            var memberLabel = memberType == MemberType.Student ? $"Student ID {memberId}" : $"Faculty ID {memberId}";
            await _logService.LogActivityAsync(
                "Book Checkout",
                $"Book {copy.AccessionNumber} successfully checked out to {memberLabel}.",
                issuedByUserId);
            return issueRecord;
        }

        public async Task<ReceiveRecord> ReceiveBookAsync(string accessionNumber, string condition, decimal collectedAmount, string? waiverReason, string? remarks, int receivedByUserId)
        {
            await RequireAsync(Permissions.ReceiveBook);
            if (string.IsNullOrWhiteSpace(accessionNumber))
            {
                throw new ArgumentException("Accession number is required.");
            }

            if (collectedAmount < 0)
            {
                throw new ArgumentException("The collected amount cannot be negative.");
            }

            var trimmed = accessionNumber.Trim().ToLowerInvariant();
            var issueRecord = await _context.IssueRecords
                .Include(ir => ir.BookCopy).ThenInclude(bc => bc.BookMaster)
                .Include(ir => ir.ReceiveRecord)
                .FirstOrDefaultAsync(ir => ir.AccessionNumber.ToLower() == trimmed && ir.ReceiveRecord == null);
            if (issueRecord == null)
            {
                throw new InvalidOperationException($"No active borrow record found for Accession Number '{accessionNumber.Trim()}'.");
            }

            var receivedAt = DateTime.UtcNow;
            var fine = ReturnFineCalculator.Calculate(
                issueRecord.ExpectedReturnDate,
                receivedAt,
                issueRecord.FinePerDay,
                condition,
                issueRecord.BookCopy.BookMaster.PurchasePrice,
                await GetReplacementSurchargeAsync());
            if (collectedAmount > fine.Total)
            {
                throw new ArgumentException($"The collected amount cannot be more than the fine of Rs. {fine.Total:N0}.");
            }

            var remaining = fine.Total - collectedAmount;
            var isWaived = remaining > 0 && !string.IsNullOrWhiteSpace(waiverReason);
            if (isWaived)
            {
                await RequireAsync(Permissions.ManageFines);
            }

            if (fine.Total > 0)
            {
                _context.Fines.Add(CreateFine(
                    issueRecord,
                    condition,
                    fine,
                    collectedAmount,
                    isWaived ? remaining : 0,
                    waiverReason,
                    receivedAt,
                    receivedByUserId));
            }

            var receiveRecord = new ReceiveRecord
            {
                IssueRecordId = issueRecord.Id,
                ReceiveDate = receivedAt,
                FineType = condition == ReturnFineCalculator.NormalCondition ? "Overdue" : condition,
                FineAmount = fine.Total,
                Reason = condition,
                Remarks = remarks,
                BookConditionAfterReturn = condition,
                FineCollectedOrUnpaid = collectedAmount >= fine.Total ? "Paid" : isWaived ? "Waived" : "Unpaid",
                FineWaiverReason = waiverReason,
                ReceivedByUserId = receivedByUserId
            };
            _context.ReceiveRecords.Add(receiveRecord);

            var copy = issueRecord.BookCopy;
            copy.AvailabilityStatus = condition switch
            {
                ReturnFineCalculator.LostCondition => BookStatus.Lost,
                ReturnFineCalculator.DamagedCondition => BookStatus.Damaged,
                _ => BookStatus.Available
            };
            copy.PhysicalCondition = condition;
            copy.CurrentHolderType = null;
            copy.CurrentHolderId = null;
            copy.LastReceivedDate = receivedAt;
            await _context.SaveChangesAsync();

            await _logService.LogActivityAsync(
                "Book Check-in",
                $"Book {copy.AccessionNumber} returned in {condition} condition. Fine: Rs. {fine.Total:N0}.",
                receivedByUserId);
            await ServeReservationQueueAsync(copy, receivedByUserId);
            return receiveRecord;
        }

        public async Task<IssueRecord> RenewBookAsync(int issueRecordId, int renewedByUserId)
        {
            await RequireAsync(Permissions.IssueBook);
            var record = await _context.IssueRecords
                .Include(ir => ir.BookCopy)
                .FirstOrDefaultAsync(ir => ir.Id == issueRecordId && ir.ReceiveRecord == null);
            if (record == null)
            {
                throw new InvalidOperationException("This loan is no longer open.");
            }

            var maximum = await GetMaximumRenewalsAsync();
            if (record.RenewalCount >= maximum)
            {
                throw new InvalidOperationException(maximum == 0
                    ? "Renewals are turned off in Settings."
                    : $"This loan was already renewed {record.RenewalCount} time(s), which is the limit.");
            }

            if (OverdueCalculator.CalculateOverdueDaysFromUtc(record.ExpectedReturnDate, DateTime.UtcNow) > 0)
            {
                throw new InvalidOperationException("This loan is overdue. Receive the material and settle the fine first.");
            }

            if (await GetWaitingReservationCountAsync(record.BookCopy.BookMasterId) > 0)
            {
                throw new InvalidOperationException("Another member is waiting for this title.");
            }

            var isActive = record.MemberType == MemberType.Student
                ? await _context.Students.AnyAsync(s => s.Id == record.StudentId && s.ActiveStatus)
                : await _context.FacultyStaff.AnyAsync(fs => fs.Id == record.FacultyStaffId && fs.ActiveStatus);
            if (!isActive)
            {
                throw new InvalidOperationException("The member account is deactivated.");
            }

            // A full new loan period starts today. A renewal must never shorten the time the member already has.
            var dueDate = DateTime.UtcNow.AddDays(await GetIssueDaysAsync(record.MemberType));
            if (dueDate.ToLocalTime().Date <= DateTime.SpecifyKind(record.ExpectedReturnDate, DateTimeKind.Utc).ToLocalTime().Date)
            {
                throw new InvalidOperationException("This loan already has a full loan period from today.");
            }

            record.ExpectedReturnDate = dueDate;
            record.RenewalCount++;
            record.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            await _logService.LogActivityAsync(
                "Book Renewal",
                $"Loan of copy {record.AccessionNumber} extended to {dueDate.ToLocalTime():dd-MMM-yyyy}. Renewal {record.RenewalCount} of {maximum}.",
                renewedByUserId);
            return record;
        }

        public async Task<int> GetMaximumRenewalsAsync() =>
            int.TryParse(await ReadAsync("MaximumRenewals"), out var value) && value >= 0 ? value : 2;

        // ==========================================
        // HELPERS
        // ==========================================
        private static Fine CreateFine(
            IssueRecord issue,
            string condition,
            ReturnFine fine,
            decimal collected,
            decimal waived,
            string? waiverReason,
            DateTime receivedAt,
            int userId)
        {
            var balance = fine.Total - collected - waived;
            var record = new Fine
            {
                FineRecordNumber = FineNumbers.CreateFineNumber(),
                MemberType = issue.MemberType,
                StudentId = issue.StudentId,
                FacultyStaffId = issue.FacultyStaffId,
                IssueRecordId = issue.Id,
                AccessionNumber = issue.AccessionNumber,
                FineType = condition == ReturnFineCalculator.NormalCondition ? "Overdue" : condition,
                FinePerDay = issue.FinePerDay,
                DaysOverdue = fine.OverdueDays,
                FineAmount = fine.Total,
                PaidAmount = collected,
                WaivedAmount = waived,
                WaiverReason = waived > 0 ? waiverReason : null,
                RemainingAmount = balance,
                PaymentStatus = balance > 0
                    ? collected > 0 ? FineStatus.Partial : FineStatus.Unpaid
                    : waived > 0 ? FineStatus.Waived : FineStatus.Paid,
                PaymentDate = collected > 0 ? receivedAt : null,
                CollectedByUserId = collected > 0 ? userId : null
            };
            if (collected > 0)
            {
                record.Payments.Add(new FinePayment
                {
                    ReceiptNumber = FineNumbers.CreateReceiptNumber(),
                    Amount = collected,
                    BalanceAfterPayment = balance,
                    PaidAt = receivedAt,
                    CollectedByUserId = userId,
                    Remarks = "Collected when the material was returned"
                });
            }

            return record;
        }

        /// <summary>
        /// Closes the member's own reservation for this title. Returns another copy that was held for it, if any.
        /// </summary>
        private async Task<BookCopy?> CompleteMemberReservationAsync(BookCopy copy, int memberId, MemberType memberType)
        {
            var reservation = await _context.Reservations.FirstOrDefaultAsync(r =>
                r.BookMasterId == copy.BookMasterId &&
                r.MemberType == memberType &&
                (memberType == MemberType.Student ? r.StudentId : r.FacultyStaffId) == memberId &&
                (r.Status == ReservationStatus.Pending || r.Status == ReservationStatus.Available));
            if (reservation == null)
            {
                return null;
            }

            var freedCopy = reservation.AccessionNumber == copy.AccessionNumber
                ? null
                : await _queueProcessor.ReleaseHeldCopyAsync(reservation);
            reservation.Status = ReservationStatus.Issued;
            reservation.AccessionNumber = copy.AccessionNumber;
            return freedCopy;
        }

        private async Task ServeReservationQueueAsync(BookCopy copy, int userId)
        {
            if (_notificationService == null)
            {
                return;
            }

            var held = await _queueProcessor.HoldForNextMemberAsync(copy, userId);
            if (held == null)
            {
                return;
            }

            var pendingEmailId = await _context.NotificationRecords
                .Where(nr => nr.DeduplicationKey == $"reservation:{held.Value.Reservation.Id}:available:email" &&
                             nr.Status == NotificationStatus.Pending)
                .Select(nr => (int?)nr.Id)
                .FirstOrDefaultAsync();
            if (pendingEmailId.HasValue)
            {
                await _notificationService.SendNotificationAsync(pendingEmailId.Value, userId);
            }
        }

        private IQueryable<IssueRecord> ActiveIssues(int memberId, MemberType memberType) =>
            _context.IssueRecords.Where(ir =>
                ir.MemberType == memberType &&
                ir.ReceiveRecord == null &&
                (memberType == MemberType.Student ? ir.StudentId : ir.FacultyStaffId) == memberId);

        private Task RequireAsync(string permission) =>
            _permissionService?.RequireAnyAsync(permission) ?? Task.CompletedTask;

        private async Task<string?> ReadAsync(string key) =>
            await _context.SystemSettings.AsNoTracking()
                .Where(setting => setting.Key == key)
                .Select(setting => setting.Value)
                .FirstOrDefaultAsync();

        private async Task<int> ReadIntAsync(string key, int fallback) =>
            int.TryParse(await ReadAsync(key), out var value) && value > 0 ? value : fallback;

        private async Task<decimal> ReadDecimalAsync(string key, decimal fallback) =>
            decimal.TryParse(await ReadAsync(key), NumberStyles.Number, CultureInfo.InvariantCulture, out var value) && value >= 0
                ? value
                : fallback;
    }
}
