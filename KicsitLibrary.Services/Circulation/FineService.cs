using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Helpers;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Data;
using Microsoft.EntityFrameworkCore;

namespace KicsitLibrary.Services.Circulation
{
    public sealed class FineService(
        KicsitLibraryDbContext context,
        IAuthenticationService authenticationService,
        IPermissionService permissionService,
        INotificationService notificationService,
        IActivityLogService activityLogService) : IFineService
    {
        public async Task<FineSummary> GetSummaryAsync(CancellationToken cancellationToken = default)
        {
            var fines = await context.Fines.AsNoTracking()
                .Select(fine => new
                {
                    fine.MemberType,
                    fine.StudentId,
                    fine.FacultyStaffId,
                    fine.FineAmount,
                    fine.PaidAmount,
                    fine.WaivedAmount,
                    fine.RemainingAmount
                })
                .ToListAsync(cancellationToken);
            return new FineSummary
            {
                TotalFines = fines.Sum(fine => fine.FineAmount),
                UnpaidFines = fines.Sum(fine => fine.RemainingAmount),
                PaidFines = fines.Sum(fine => fine.PaidAmount),
                WaivedFines = fines.Sum(fine => fine.WaivedAmount),
                CollectedToday = await FineTotals.GetCollectedSinceAsync(context, DateTime.Today, cancellationToken),
                MembersWithOutstandingFines = fines
                    .Where(fine => fine.RemainingAmount > 0)
                    .Select(fine => (fine.MemberType, Id: fine.StudentId ?? fine.FacultyStaffId))
                    .Distinct()
                    .Count()
            };
        }

        public async Task<IReadOnlyList<FineListItem>> SearchAsync(
            FineFilter filter,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(filter);
            var query = Details();
            if (filter.Status.HasValue)
            {
                query = query.Where(fine => fine.PaymentStatus == filter.Status.Value);
            }

            if (filter.OutstandingOnly)
            {
                query = query.Where(fine =>
                    fine.PaymentStatus == FineStatus.Unpaid || fine.PaymentStatus == FineStatus.Partial);
            }

            if (filter.MaterialType.HasValue)
            {
                query = query.Where(fine => fine.IssueRecord.BookCopy.BookMaster.MaterialType == filter.MaterialType.Value);
            }

            var from = filter.FromDate?.Date;
            var to = filter.ToDate?.Date;
            if (FinancialYearState.TryGetRange(filter.FinancialYear, out var yearStart, out var yearEnd))
            {
                from = from > yearStart ? from : yearStart;
                to = to < yearEnd ? to : yearEnd;
            }

            if (from.HasValue)
            {
                var start = DateTime.SpecifyKind(from.Value, DateTimeKind.Local).ToUniversalTime();
                query = query.Where(fine => fine.CreatedAt >= start);
            }

            if (to.HasValue)
            {
                var end = DateTime.SpecifyKind(to.Value.AddDays(1), DateTimeKind.Local).ToUniversalTime();
                query = query.Where(fine => fine.CreatedAt < end);
            }

            if (!string.IsNullOrWhiteSpace(filter.Department))
            {
                query = query.Where(fine =>
                    (fine.Student != null && fine.Student.Department == filter.Department) ||
                    (fine.FacultyStaff != null && fine.FacultyStaff.Department == filter.Department));
            }

            if (!string.IsNullOrWhiteSpace(filter.SearchText))
            {
                var term = filter.SearchText.Trim().ToLowerInvariant();
                query = query.Where(fine =>
                    fine.FineRecordNumber.ToLower().Contains(term) ||
                    fine.AccessionNumber.ToLower().Contains(term) ||
                    (fine.Student != null &&
                     (fine.Student.Name.ToLower().Contains(term) ||
                      fine.Student.RegistrationNumber.ToLower().Contains(term) ||
                      (fine.Student.CNIC != null && fine.Student.CNIC.Contains(term)))) ||
                    (fine.FacultyStaff != null &&
                     (fine.FacultyStaff.Name.ToLower().Contains(term) ||
                      fine.FacultyStaff.PersonnelNumber.ToLower().Contains(term) ||
                      (fine.FacultyStaff.CNIC != null && fine.FacultyStaff.CNIC.Contains(term)))));
            }

            var fines = await query
                .OrderByDescending(fine => fine.CreatedAt)
                .Take(1000)
                .ToListAsync(cancellationToken);
            var issueIds = fines.Select(fine => fine.IssueRecordId).ToList();
            var reminders = await context.NotificationRecords.AsNoTracking()
                .Where(item =>
                    item.NotificationType == NotificationType.FinePendingReminder &&
                    item.Channel == "Email" &&
                    item.IssueRecordId.HasValue && issueIds.Contains(item.IssueRecordId.Value))
                .OrderByDescending(item => item.CreatedAt)
                .ToListAsync(cancellationToken);
            var latest = reminders
                .GroupBy(item => item.IssueRecordId!.Value)
                .ToDictionary(group => group.Key, group => group.First());
            return fines.Select(fine => Map(fine, latest.GetValueOrDefault(fine.IssueRecordId))).ToList();
        }

        public async Task<FineOperationResult> CollectPaymentAsync(int fineId, decimal amount, string? remarks)
        {
            await permissionService.RequireAnyAsync(Permissions.ManageFines);
            var fine = await context.Fines.FirstOrDefaultAsync(item => item.Id == fineId);
            if (fine == null)
            {
                return Failure("The fine record was not found.");
            }

            if (amount <= 0)
            {
                return Failure("The payment must be more than zero.");
            }

            if (amount > fine.RemainingAmount)
            {
                return Failure($"The payment cannot be more than the balance of Rs. {fine.RemainingAmount:N0}.");
            }

            var userId = authenticationService.CurrentUser!.Id;
            fine.PaidAmount += amount;
            fine.RemainingAmount -= amount;
            fine.PaymentStatus = fine.RemainingAmount == 0 ? FineStatus.Paid : FineStatus.Partial;
            fine.PaymentDate = DateTime.UtcNow;
            fine.CollectedByUserId = userId;
            var payment = new FinePayment
            {
                FineId = fine.Id,
                ReceiptNumber = FineNumbers.CreateReceiptNumber(),
                Amount = amount,
                BalanceAfterPayment = fine.RemainingAmount,
                PaidAt = fine.PaymentDate.Value,
                CollectedByUserId = userId,
                Remarks = string.IsNullOrWhiteSpace(remarks) ? null : remarks.Trim()
            };
            context.FinePayments.Add(payment);
            await context.SaveChangesAsync();
            await activityLogService.LogActivityAsync(
                "Fine Collected",
                $"Collected Rs. {amount:N0} for {fine.FineRecordNumber}. Receipt {payment.ReceiptNumber}.",
                userId);
            return new FineOperationResult
            {
                Succeeded = true,
                Message = $"Rs. {amount:N0} was recorded. Remaining balance: Rs. {fine.RemainingAmount:N0}.",
                Receipt = await GetLatestReceiptAsync(fineId)
            };
        }

        public async Task<FineOperationResult> WaiveAsync(int fineId, decimal amount, string reason)
        {
            await permissionService.RequireAnyAsync(Permissions.ManageFines);
            if (string.IsNullOrWhiteSpace(reason))
            {
                return Failure("Enter the reason for the waiver.");
            }

            var fine = await context.Fines.FirstOrDefaultAsync(item => item.Id == fineId);
            if (fine == null)
            {
                return Failure("The fine record was not found.");
            }

            if (amount <= 0 || amount > fine.RemainingAmount)
            {
                return Failure($"The waiver must be between Rs. 1 and the balance of Rs. {fine.RemainingAmount:N0}.");
            }

            fine.WaivedAmount += amount;
            fine.RemainingAmount -= amount;
            fine.WaiverReason = reason.Trim();
            fine.PaymentStatus = fine.RemainingAmount == 0
                ? FineStatus.Waived
                : fine.PaidAmount > 0 ? FineStatus.Partial : FineStatus.Unpaid;
            await context.SaveChangesAsync();
            await activityLogService.LogActivityAsync(
                "Fine Waived",
                $"Waived Rs. {amount:N0} for {fine.FineRecordNumber}. Reason: {reason.Trim()}",
                authenticationService.CurrentUser!.Id);
            return new FineOperationResult
            {
                Succeeded = true,
                Message = $"Rs. {amount:N0} was waived. Remaining balance: Rs. {fine.RemainingAmount:N0}."
            };
        }

        public async Task<FineReceipt?> GetLatestReceiptAsync(int fineId)
        {
            var fine = await Details()
                .Include(item => item.CollectedByUser)
                .FirstOrDefaultAsync(item => item.Id == fineId);
            if (fine == null || fine.PaidAmount <= 0)
            {
                return null;
            }

            var payment = await context.FinePayments.AsNoTracking()
                .Where(item => item.FineId == fineId)
                .OrderByDescending(item => item.PaidAt)
                .ThenByDescending(item => item.Id)
                .FirstOrDefaultAsync();
            var item = Map(fine, null);
            return new FineReceipt
            {
                // Payments taken before the payment ledger existed only have the totals on the fine itself.
                ReceiptNumber = payment?.ReceiptNumber ?? fine.FineRecordNumber,
                FineNumber = fine.FineRecordNumber,
                MemberName = item.MemberName,
                MemberNumber = item.MemberNumber,
                AccessionNumber = fine.AccessionNumber,
                MaterialTitle = item.MaterialTitle,
                FineAmount = fine.FineAmount,
                AmountPaid = payment?.Amount ?? fine.PaidAmount,
                BalanceAfterPayment = payment?.BalanceAfterPayment ?? fine.RemainingAmount,
                PaidAt = (payment?.PaidAt ?? fine.PaymentDate ?? fine.CreatedAt).ToLocalTime(),
                CollectedBy = payment == null
                    ? fine.CollectedByUser?.FullName ?? string.Empty
                    : await context.Users.AsNoTracking()
                          .Where(user => user.Id == payment.CollectedByUserId)
                          .Select(user => user.FullName)
                          .FirstOrDefaultAsync() ?? string.Empty
            };
        }

        public async Task<FineOperationResult> SendReminderAsync(int fineId)
        {
            await permissionService.RequireAnyAsync(Permissions.ManageFines);
            var fine = await Details().FirstOrDefaultAsync(item => item.Id == fineId);
            if (fine == null || fine.RemainingAmount <= 0)
            {
                return Failure("This fine has no outstanding balance.");
            }

            var userId = authenticationService.CurrentUser?.Id;
            var created = await QueueReminderAsync(fine, userId);
            if (!created.Created)
            {
                return Failure(created.Message);
            }

            if (created.Notification.Status == NotificationStatus.Failed)
            {
                return Failure("The member has no email address. The reminder was recorded as missing email.");
            }

            var delivery = await notificationService.SendNotificationAsync(created.Notification.Id, userId);
            return new FineOperationResult
            {
                Succeeded = delivery.Succeeded,
                Message = delivery.Succeeded
                    ? "The fine reminder was accepted by the mail server."
                    : $"The reminder is saved but was not sent. {delivery.Message}"
            };
        }

        public async Task<int> CreateDueRemindersAsync(CancellationToken cancellationToken = default)
        {
            var fines = await Details()
                .Where(fine => fine.PaymentStatus == FineStatus.Unpaid || fine.PaymentStatus == FineStatus.Partial)
                .ToListAsync(cancellationToken);
            var created = 0;
            foreach (var fine in fines.Where(fine => fine.RemainingAmount > 0))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if ((await QueueReminderAsync(fine, null)).Created)
                {
                    created++;
                }
            }

            return created;
        }

        private async Task<NotificationCreateResult> QueueReminderAsync(Fine fine, int? userId)
        {
            var item = Map(fine, null);
            var email = fine.Student?.Email ?? fine.FacultyStaff?.Email;
            var cooldown = await context.SystemSettings.AsNoTracking()
                .Where(setting => setting.Key == "NotificationCooldownHours")
                .Select(setting => setting.Value)
                .FirstOrDefaultAsync();
            var hasEmail = !string.IsNullOrWhiteSpace(email);
            return await notificationService.CreateNotificationAsync(
                new NotificationRecord
                {
                    IssueRecordId = fine.IssueRecordId,
                    MemberType = fine.MemberType,
                    StudentId = fine.StudentId,
                    FacultyStaffId = fine.FacultyStaffId,
                    NotificationType = NotificationType.FinePendingReminder,
                    Channel = "Email",
                    RecipientName = item.MemberName,
                    RecipientCode = item.MemberNumber,
                    RecipientEmail = hasEmail ? email!.Trim() : null,
                    Subject = $"Library fine reminder: Rs. {fine.RemainingAmount:N0}",
                    Message =
                        $"Hello {item.MemberName},\n\nA library fine of Rs. {fine.RemainingAmount:N0} is outstanding for " +
                        $"'{item.MaterialTitle}' (accession {fine.AccessionNumber}, reference {fine.FineRecordNumber}).\n\n" +
                        "Please settle it at the library counter.",
                    Status = hasEmail ? NotificationStatus.Pending : NotificationStatus.Failed,
                    FailureReason = hasEmail ? "Email delivery pending." : "Recipient email is missing."
                },
                int.TryParse(cooldown, out var hours) && hours > 0 ? hours : 24,
                userId);
        }

        private IQueryable<Fine> Details() =>
            context.Fines.AsNoTracking()
                .Include(fine => fine.Student)
                .Include(fine => fine.FacultyStaff)
                .Include(fine => fine.IssueRecord).ThenInclude(issue => issue.ReceiveRecord)
                .Include(fine => fine.IssueRecord).ThenInclude(issue => issue.BookCopy).ThenInclude(copy => copy.BookMaster);

        private static FineListItem Map(Fine fine, NotificationRecord? reminder) => new()
        {
            FineId = fine.Id,
            FineNumber = fine.FineRecordNumber,
            MemberType = fine.MemberType,
            MemberId = fine.StudentId ?? fine.FacultyStaffId ?? 0,
            MemberName = fine.Student?.Name ?? fine.FacultyStaff?.Name ?? "Member record removed",
            MemberNumber = fine.Student?.RegistrationNumber ?? fine.FacultyStaff?.PersonnelNumber ?? string.Empty,
            Department = fine.Student?.Department ?? fine.FacultyStaff?.Department ?? string.Empty,
            AccessionNumber = fine.AccessionNumber,
            MaterialTitle = fine.IssueRecord?.BookCopy?.BookMaster?.Title ?? string.Empty,
            MaterialType = fine.IssueRecord?.BookCopy?.BookMaster?.MaterialType ?? MaterialType.Book,
            FineType = fine.FineType ?? string.Empty,
            CreatedAt = fine.CreatedAt.ToLocalTime(),
            IssueDate = fine.IssueRecord?.IssueDate.ToLocalTime() ?? default,
            DueDate = fine.IssueRecord?.ExpectedReturnDate.ToLocalTime() ?? default,
            ReturnDate = fine.IssueRecord?.ReceiveRecord?.ReceiveDate.ToLocalTime(),
            DaysOverdue = fine.DaysOverdue,
            FineAmount = fine.FineAmount,
            PaidAmount = fine.PaidAmount,
            WaivedAmount = fine.WaivedAmount,
            RemainingAmount = fine.RemainingAmount,
            Status = fine.PaymentStatus,
            NotificationStatus = reminder?.DeliveryState.ToString() ?? "Not sent"
        };

        private static FineOperationResult Failure(string message) => new() { Message = message };
    }

    /// <summary>Collected amounts, shared by the fines screen and the dashboard.</summary>
    internal static class FineTotals
    {
        public static async Task<decimal> GetCollectedSinceAsync(
            KicsitLibraryDbContext context,
            DateTime localStart,
            CancellationToken cancellationToken = default)
        {
            var start = DateTime.SpecifyKind(localStart, DateTimeKind.Local).ToUniversalTime();
            var recorded = await context.FinePayments.AsNoTracking()
                .Where(payment => payment.PaidAt >= start)
                .Select(payment => payment.Amount)
                .ToListAsync(cancellationToken);

            // Payments made before the ledger existed are only visible on the fine.
            var legacy = await context.Fines.AsNoTracking()
                .Where(fine => fine.PaymentDate >= start && !fine.Payments.Any())
                .Select(fine => fine.PaidAmount)
                .ToListAsync(cancellationToken);
            return recorded.Sum() + legacy.Sum();
        }
    }
}
