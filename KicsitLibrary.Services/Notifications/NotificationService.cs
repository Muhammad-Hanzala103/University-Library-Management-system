using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Data;
using Microsoft.EntityFrameworkCore;

namespace KicsitLibrary.Services.Notifications
{
    public class NotificationService : INotificationService
    {
        private const int MaximumListedNotifications = 2000;
        private const int AutomaticBatchSize = 25;
        private const int AutomaticDeliveryWindowDays = 3;
        private const string WithheldMessage = "This message contained a one time code. The content is not stored.";

        private readonly KicsitLibraryDbContext _context;
        private readonly IActivityLogService _logService;
        private readonly IEmailTransport _emailTransport;
        private readonly IEmailSettingsService _emailSettingsService;
        private readonly ISmsTransport? _smsTransport;

        public NotificationService(
            KicsitLibraryDbContext context,
            IActivityLogService logService,
            IEmailTransport emailTransport,
            IEmailSettingsService emailSettingsService,
            ISmsTransport? smsTransport = null)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _logService = logService ?? throw new ArgumentNullException(nameof(logService));
            _emailTransport = emailTransport ?? throw new ArgumentNullException(nameof(emailTransport));
            _emailSettingsService = emailSettingsService ?? throw new ArgumentNullException(nameof(emailSettingsService));
            _smsTransport = smsTransport;
        }

        public async Task<NotificationCreateResult> CreateNotificationAsync(
            NotificationRecord notification,
            int cooldownHours = 24,
            int? userId = null)
        {
            ArgumentNullException.ThrowIfNull(notification);

            if (RequiresIssueRecord(notification.NotificationType) && !notification.IssueRecordId.HasValue)
            {
                throw new InvalidOperationException("An issue record is required for notification deduplication for this notification type.");
            }

            var nowUtc = DateTime.UtcNow;
            notification.Channel = NormalizeChannel(notification.Channel);

            if (notification.Channel == "Email" && !await IsCategoryEnabledAsync(notification.NotificationType))
            {
                return new NotificationCreateResult
                {
                    Created = false,
                    Message = "Email for this notification category is turned off in Settings.",
                    Notification = notification
                };
            }

            if (notification.IssueRecordId.HasValue)
            {
                var eligibility = await CanCreateNotificationAsync(
                    notification.IssueRecordId.Value,
                    notification.NotificationType,
                    notification.Channel,
                    cooldownHours);

                if (!eligibility.CanCreate)
                {
                    return new NotificationCreateResult
                    {
                        Created = false,
                        Message = eligibility.Reason,
                        Notification = eligibility.LastNotification!
                    };
                }
                notification.DeduplicationKey = BuildDeduplicationKey(
                    notification.IssueRecordId.Value,
                    notification.NotificationType,
                    notification.Channel,
                    nowUtc);
            }
            else
            {
                notification.DeduplicationKey = $"sysalert:{Guid.NewGuid():N}";
            }

            try
            {
                await _context.NotificationRecords.AddAsync(notification);
                await _context.SaveChangesAsync();
                await _logService.LogActivityAsync(
                    "Notification Created",
                    notification.IssueRecordId.HasValue
                        ? $"{notification.Channel} {notification.NotificationType} notification created for issue {notification.IssueRecordId}."
                        : $"{notification.Channel} {notification.NotificationType} notification created.",
                    userId);

                return new NotificationCreateResult
                {
                    Created = true,
                    Message = "Notification record created.",
                    Notification = notification
                };
            }
            catch (DbUpdateException)
            {
                _context.Entry(notification).State = EntityState.Detached;
                var existing = await _context.NotificationRecords
                    .FirstOrDefaultAsync(nr => nr.DeduplicationKey == notification.DeduplicationKey);

                if (existing != null)
                {
                    return new NotificationCreateResult
                    {
                        Created = false,
                        Message = "A notification already exists in the current deduplication window.",
                        Notification = existing
                    };
                }

                throw;
            }
        }

        public async Task<IReadOnlyList<NotificationRecord>> GetNotificationsAsync()
        {
            return await _context.NotificationRecords
                .AsNoTracking()
                .OrderByDescending(nr => nr.CreatedAt)
                .ThenByDescending(nr => nr.Id)
                .Take(MaximumListedNotifications)
                .ToListAsync();
        }

        public async Task<IReadOnlyList<NotificationRecord>> GetPendingEmailNotificationsAsync()
        {
            return await _context.NotificationRecords
                .Where(notification =>
                    notification.Channel == "Email" &&
                    notification.Status == NotificationStatus.Pending)
                .OrderBy(notification => notification.CreatedAt)
                .ToListAsync();
        }

        public async Task<NotificationDeliveryResult> SendNotificationAsync(
            int notificationId,
            int? userId = null,
            CancellationToken cancellationToken = default)
        {
            var notification = await _context.NotificationRecords
                .FirstOrDefaultAsync(
                    record => record.Id == notificationId,
                    cancellationToken);
            if (notification == null)
            {
                return new NotificationDeliveryResult
                {
                    NotificationId = notificationId,
                    Message = "Notification record not found."
                };
            }

            if (notification.Channel.Equals("Email", StringComparison.OrdinalIgnoreCase))
            {
                return await DeliverEmailAsync(
                    notification,
                    userId,
                    cancellationToken);
            }
            else if (notification.Channel.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase) ||
                     notification.Channel.Equals("SMS", StringComparison.OrdinalIgnoreCase))
            {
                return await DeliverSmsOrWhatsAppAsync(
                    notification,
                    userId,
                    cancellationToken);
            }

            return await RecordBlockedDeliveryAsync(
                notification,
                $"Channel '{notification.Channel}' is not supported. Only email notification records can be sent through SMTP.",
                userId,
                keepPending: false);
        }

        /// <summary>Leaves out overdue reminders for material that came back while they were waiting.</summary>
        private IQueryable<NotificationRecord> StillRelevantNotifications() =>
            _context.NotificationRecords.Where(notification =>
                notification.NotificationType != NotificationType.OverdueReminder ||
                !_context.ReceiveRecords.Any(received => received.IssueRecordId == notification.IssueRecordId));

        public async Task<NotificationBatchDeliveryResult> SendPendingEmailNotificationsAsync(
            int? userId = null,
            CancellationToken cancellationToken = default)
        {
            var result = new NotificationBatchDeliveryResult();
            var pendingIds = await StillRelevantNotifications()
                .Where(notification =>
                    notification.Channel == "Email" &&
                    notification.Status == NotificationStatus.Pending)
                .OrderBy(notification => notification.CreatedAt)
                .Select(notification => notification.Id)
                .ToListAsync(cancellationToken);

            await DeliverBatchAsync(pendingIds, result, userId, cancellationToken);

            result.Message =
                $"Processed {result.ProcessedCount}; sent {result.SentCount}; " +
                $"failed {result.FailedCount}; skipped {result.SkippedCount}.";
            await _logService.LogActivityAsync(
                "Pending Email Processing Completed",
                result.Message,
                userId);

            return result;
        }

        public async Task<NotificationBatchDeliveryResult> RetryFailedEmailNotificationsAsync(
            int? userId = null,
            CancellationToken cancellationToken = default)
        {
            var maximum = (await _emailSettingsService.GetOptionsAsync()).MaxNotificationRetryCount;
            var failedIds = await StillRelevantNotifications()
                .Where(notification =>
                    notification.Channel == "Email" &&
                    notification.Status == NotificationStatus.Failed &&
                    notification.RetryCount < maximum &&
                    notification.RecipientEmail != null && notification.RecipientEmail != string.Empty &&
                    notification.NotificationType != NotificationType.TwoFactorOtp &&
                    notification.NotificationType != NotificationType.PasswordReset)
                .OrderBy(notification => notification.CreatedAt)
                .Select(notification => notification.Id)
                .ToListAsync(cancellationToken);
            var result = new NotificationBatchDeliveryResult();
            await DeliverBatchAsync(failedIds, result, userId, cancellationToken);
            result.Message = result.ProcessedCount == 0
                ? "There is no failed email that can be retried."
                : $"Retried {result.ProcessedCount}; sent {result.SentCount}; " +
                  $"failed {result.FailedCount}; skipped {result.SkippedCount}.";
            await _logService.LogActivityAsync("Failed Email Retry Completed", result.Message, userId);
            return result;
        }

        public async Task<NotificationBatchDeliveryResult> ProcessAutomaticDeliveryAsync(
            CancellationToken cancellationToken = default)
        {
            var result = new NotificationBatchDeliveryResult();
            var validation = await _emailSettingsService.ValidateAsync();
            if (!validation.IsValid)
            {
                result.Message = validation.Message;
                return result;
            }

            // Old records are left for staff to decide, so turning email on does not send a backlog.
            var now = DateTime.UtcNow;
            var oldest = now.AddDays(-AutomaticDeliveryWindowDays);
            var maximum = validation.Options.MaxNotificationRetryCount;
            var candidates = await StillRelevantNotifications()
                .AsNoTracking()
                .Where(notification =>
                    notification.Channel == "Email" &&
                    notification.CreatedAt >= oldest &&
                    notification.RecipientEmail != null && notification.RecipientEmail != string.Empty &&
                    notification.NotificationType != NotificationType.TwoFactorOtp &&
                    notification.NotificationType != NotificationType.PasswordReset &&
                    (notification.Status == NotificationStatus.Pending ||
                     (notification.Status == NotificationStatus.Failed &&
                      notification.RetryCount > 0 && notification.RetryCount < maximum)))
                .OrderBy(notification => notification.CreatedAt)
                .Select(notification => new
                {
                    notification.Id,
                    notification.RetryCount,
                    notification.LastAttemptAt
                })
                .ToListAsync(cancellationToken);

            // Each failure waits longer than the one before it: 5, 20 and then 45 minutes.
            var due = candidates
                .Where(item => item.RetryCount == 0 || item.LastAttemptAt == null ||
                               item.LastAttemptAt.Value.AddMinutes(5 * item.RetryCount * item.RetryCount) <= now)
                .Take(AutomaticBatchSize)
                .Select(item => item.Id)
                .ToList();
            await DeliverBatchAsync(due, result, null, cancellationToken);
            if (result.ProcessedCount > 0)
            {
                result.Message =
                    $"Processed {result.ProcessedCount}; sent {result.SentCount}; " +
                    $"failed {result.FailedCount}; skipped {result.SkippedCount}.";
                await _logService.LogActivityAsync("Automatic Email Delivery", result.Message);
            }

            return result;
        }

        public async Task<NotificationDeliveryResult> SendSensitiveEmailAsync(
            NotificationRecord record,
            string plainTextBody,
            string? htmlBody,
            int? userId = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(record);
            record.Channel = "Email";
            record.Message = WithheldMessage;
            record.Status = NotificationStatus.Failed;
            record.DeduplicationKey = $"sensitive:{Guid.NewGuid():N}";
            _context.NotificationRecords.Add(record);

            var validation = await _emailSettingsService.ValidateAsync();
            var problem = string.IsNullOrWhiteSpace(record.RecipientEmail)
                ? "Recipient email is missing."
                : validation.IsValid ? null : validation.Message;
            if (problem != null)
            {
                return await RecordBlockedDeliveryAsync(record, problem, userId, keepPending: false);
            }

            return await TransmitAsync(
                record,
                plainTextBody,
                htmlBody,
                validation.Options,
                userId,
                cancellationToken);
        }

        private async Task DeliverBatchAsync(
            IReadOnlyList<int> notificationIds,
            NotificationBatchDeliveryResult result,
            int? userId,
            CancellationToken cancellationToken)
        {
            foreach (var notificationId in notificationIds)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var delivery = await SendNotificationAsync(
                    notificationId,
                    userId,
                    cancellationToken);
                result.ProcessedCount++;
                if (delivery.Succeeded)
                {
                    result.SentCount++;
                }
                else if (delivery.Attempted)
                {
                    result.FailedCount++;
                }
                else
                {
                    result.SkippedCount++;
                }
            }
        }

        public async Task<NotificationDeliveryResult> RetryNotificationRecordAsync(
            int notificationId,
            int? userId = null)
        {
            var notification = await _context.NotificationRecords
                .FirstOrDefaultAsync(nr => nr.Id == notificationId);
            if (notification == null)
            {
                return new NotificationDeliveryResult
                {
                    NotificationId = notificationId,
                    Message = "Notification record not found."
                };
            }

            if (notification.Channel.Equals("Email", StringComparison.OrdinalIgnoreCase))
            {
                return await DeliverEmailAsync(
                    notification,
                    userId,
                    CancellationToken.None);
            }
            else if (notification.Channel.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase) ||
                     notification.Channel.Equals("SMS", StringComparison.OrdinalIgnoreCase))
            {
                return await DeliverSmsOrWhatsAppAsync(
                    notification,
                    userId,
                    CancellationToken.None);
            }

            return await RecordBlockedDeliveryAsync(
                notification,
                $"Channel '{notification.Channel}' is not supported for retry.",
                userId,
                keepPending: notification.Status == NotificationStatus.Pending);
        }

        public Task<EmailSettingsValidationResult> ValidateEmailSettingsAsync()
        {
            return _emailSettingsService.ValidateAsync();
        }

        private async Task<NotificationDeliveryResult> DeliverEmailAsync(
            NotificationRecord notification,
            int? userId,
            CancellationToken cancellationToken)
        {
            if (!notification.Channel.Equals("Email", StringComparison.OrdinalIgnoreCase))
            {
                return await RecordBlockedDeliveryAsync(
                    notification,
                    "Only email notification records can be sent through SMTP.",
                    userId,
                    keepPending: notification.Status == NotificationStatus.Pending);
            }

            if (notification.Status == NotificationStatus.Sent)
            {
                return await RecordBlockedDeliveryAsync(
                    notification,
                    "Notification has already been sent.",
                    userId,
                    keepPending: false);
            }

            if (notification.ContainsWithheldContent)
            {
                return await RecordBlockedDeliveryAsync(
                    notification,
                    "One time codes cannot be sent again. The person must request a new code.",
                    userId,
                    keepPending: false);
            }

            if (string.IsNullOrWhiteSpace(notification.RecipientEmail))
            {
                return await RecordBlockedDeliveryAsync(
                    notification,
                    "Recipient email is missing.",
                    userId,
                    keepPending: false);
            }

            var validation = await _emailSettingsService.ValidateAsync();
            if (!validation.IsEnabled)
            {
                return await RecordBlockedDeliveryAsync(
                    notification,
                    validation.Message,
                    userId,
                    keepPending: true);
            }

            if (!validation.IsValid)
            {
                return await RecordBlockedDeliveryAsync(
                    notification,
                    validation.Message,
                    userId,
                    keepPending: false);
            }

            var options = validation.Options;
            if (notification.RetryCount >= options.MaxNotificationRetryCount)
            {
                return await RecordBlockedDeliveryAsync(
                    notification,
                    $"Maximum retry count of {options.MaxNotificationRetryCount} reached.",
                    userId,
                    keepPending: false);
            }

            return await TransmitAsync(
                notification,
                notification.Message,
                null,
                options,
                userId,
                cancellationToken);
        }

        private async Task<NotificationDeliveryResult> TransmitAsync(
            NotificationRecord notification,
            string plainTextBody,
            string? htmlBody,
            EmailTransportOptions options,
            int? userId,
            CancellationToken cancellationToken)
        {
            notification.RetryCount++;
            notification.LastAttemptAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(cancellationToken);

            EmailSendResult sendResult;
            try
            {
                sendResult = await _emailTransport.SendAsync(
                    new EmailMessage
                    {
                        ToEmail = notification.RecipientEmail!,
                        ToName = notification.RecipientName,
                        Subject = notification.Subject,
                        PlainTextBody = plainTextBody,
                        HtmlBody = htmlBody,
                        FromEmail = options.FromEmail,
                        FromName = options.FromName
                    },
                    options,
                    cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                sendResult = new EmailSendResult
                {
                    Succeeded = false,
                    FailureReason = ex.Message
                };
            }

            if (sendResult.Succeeded)
            {
                notification.Status = NotificationStatus.Sent;
                notification.SentAt = sendResult.SentAt ?? DateTime.UtcNow;
                notification.FailureReason = null;
            }
            else
            {
                notification.Status = NotificationStatus.Failed;
                notification.SentAt = null;
                notification.FailureReason = SanitizeFailureReason(
                    string.IsNullOrWhiteSpace(sendResult.FailureReason)
                        ? "Email transport failed without a reason."
                        : sendResult.FailureReason,
                    options.Password);
            }

            await _context.SaveChangesAsync(CancellationToken.None);
            var activityDetail = sendResult.Succeeded
                ? $"Email notification {notification.Id} sent to {notification.RecipientCode}."
                : $"Email notification {notification.Id} failed for {notification.RecipientCode}: {notification.FailureReason}";
            await _logService.LogActivityAsync(
                sendResult.Succeeded ? "Email Delivery Succeeded" : "Email Delivery Failed",
                activityDetail,
                userId);

            return new NotificationDeliveryResult
            {
                NotificationId = notification.Id,
                Succeeded = sendResult.Succeeded,
                Attempted = true,
                Message = sendResult.Succeeded
                    ? "Email sent successfully."
                    : notification.FailureReason ?? "Email delivery failed.",
                Notification = notification
            };
        }

        private async Task<NotificationDeliveryResult> RecordBlockedDeliveryAsync(
            NotificationRecord notification,
            string reason,
            int? userId,
            bool keepPending)
        {
            notification.Status = keepPending
                ? NotificationStatus.Pending
                : NotificationStatus.Failed;
            notification.FailureReason = reason;
            await _context.SaveChangesAsync();
            await _logService.LogActivityAsync(
                $"{notification.Channel} Delivery Blocked",
                $"Notification {notification.Id} was not sent: {reason}",
                userId);

            return new NotificationDeliveryResult
            {
                NotificationId = notification.Id,
                Succeeded = false,
                Attempted = false,
                Message = reason,
                Notification = notification
            };
        }

        private async Task<NotificationDeliveryResult> DeliverSmsOrWhatsAppAsync(
            NotificationRecord notification,
            int? userId,
            CancellationToken cancellationToken)
        {
            bool isWhatsApp = notification.Channel.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase);

            var settings = await _context.SystemSettings
                .Where(s => s.Group == "Notifications")
                .ToDictionaryAsync(s => s.Key, s => s.Value, cancellationToken);

            var enabledKey = isWhatsApp ? "WhatsAppNotificationEnabled" : "SmsNotificationEnabled";
            var isEnabled = settings.TryGetValue(enabledKey, out var enabledVal) && bool.TryParse(enabledVal, out var parsedEnabled) && parsedEnabled;

            if (!isEnabled)
            {
                return await RecordBlockedDeliveryAsync(
                    notification,
                    $"{notification.Channel} notifications are disabled.",
                    userId,
                    keepPending: true);
            }

            string recipientPhone = string.Empty;
            if (notification.StudentId.HasValue)
            {
                var student = await _context.Students.FindAsync(new object[] { notification.StudentId.Value }, cancellationToken);
                recipientPhone = student?.Phone ?? string.Empty;
            }
            else if (notification.FacultyStaffId.HasValue)
            {
                var faculty = await _context.FacultyStaff.FindAsync(new object[] { notification.FacultyStaffId.Value }, cancellationToken);
                recipientPhone = faculty?.Phone ?? string.Empty;
            }

            if (string.IsNullOrWhiteSpace(recipientPhone))
            {
                return await RecordBlockedDeliveryAsync(
                    notification,
                    "Recipient phone number is missing.",
                    userId,
                    keepPending: false);
            }

            var maxRetryStr = settings.TryGetValue("MaxNotificationRetryCount", out var maxVal) ? maxVal : "3";
            var maxRetry = int.TryParse(maxRetryStr, out var rVal) ? rVal : 3;
            if (notification.RetryCount >= maxRetry)
            {
                return await RecordBlockedDeliveryAsync(
                    notification,
                    $"Maximum retry count of {maxRetry} reached.",
                    userId,
                    keepPending: false);
            }

            if (_smsTransport == null)
            {
                return await RecordBlockedDeliveryAsync(
                    notification,
                    "No SMS provider is available.",
                    userId,
                    keepPending: true);
            }

            notification.RetryCount++;
            notification.LastAttemptAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(cancellationToken);

            var sendResult = await _smsTransport.SendSmsAsync(recipientPhone, notification.Message, isWhatsApp, cancellationToken);

            if (sendResult.Succeeded)
            {
                notification.Status = NotificationStatus.Sent;
                notification.SentAt = DateTime.UtcNow;
                notification.FailureReason = null;
            }
            else
            {
                notification.Status = NotificationStatus.Failed;
                notification.SentAt = null;
                var authToken = settings.TryGetValue("SmsTwilioAuthToken", out var tokenVal) ? tokenVal : string.Empty;
                notification.FailureReason = string.IsNullOrEmpty(authToken)
                    ? sendResult.FailureReason
                    : sendResult.FailureReason?.Replace(authToken, "[REDACTED]", StringComparison.Ordinal);
            }

            await _context.SaveChangesAsync(CancellationToken.None);

            var channelLabel = isWhatsApp ? "WhatsApp" : "SMS";
            var activityDetail = sendResult.Succeeded
                ? $"{channelLabel} notification {notification.Id} sent to {notification.RecipientCode}."
                : $"{channelLabel} notification {notification.Id} failed for {notification.RecipientCode}: {notification.FailureReason}";

            await _logService.LogActivityAsync(
                sendResult.Succeeded ? $"{channelLabel} Delivery Succeeded" : $"{channelLabel} Delivery Failed",
                activityDetail,
                userId);

            return new NotificationDeliveryResult
            {
                NotificationId = notification.Id,
                Succeeded = sendResult.Succeeded,
                Attempted = true,
                Message = sendResult.Succeeded
                    ? $"{channelLabel} sent successfully."
                    : notification.FailureReason ?? $"{channelLabel} delivery failed.",
                Notification = notification
            };
        }

        private static string SanitizeFailureReason(string reason, string password)
        {
            return string.IsNullOrEmpty(password)
                ? reason
                : reason.Replace(password, "[REDACTED]", StringComparison.Ordinal);
        }

        public async Task<NotificationRecord> MarkAsReadAsync(
            int notificationId,
            int? userId = null)
        {
            var notification = await _context.NotificationRecords
                .FirstOrDefaultAsync(nr => nr.Id == notificationId);
            if (notification == null)
            {
                throw new InvalidOperationException("Notification record not found.");
            }

            notification.ReadAt ??= DateTime.UtcNow;
            await _context.SaveChangesAsync();
            await _logService.LogActivityAsync(
                "Notification Read",
                $"Notification {notification.Id} marked as read.",
                userId);

            return notification;
        }

        public async Task<NotificationRecord?> GetLastNotificationForIssueAsync(
            int issueRecordId,
            NotificationType notificationType,
            string channel)
        {
            var normalizedChannel = NormalizeChannel(channel);
            return await _context.NotificationRecords
                .Where(nr =>
                    nr.IssueRecordId == issueRecordId &&
                    nr.NotificationType == notificationType &&
                    nr.Channel == normalizedChannel)
                .OrderByDescending(nr => nr.CreatedAt)
                .FirstOrDefaultAsync();
        }

        public async Task<NotificationEligibilityResult> CanCreateNotificationAsync(
            int issueRecordId,
            NotificationType notificationType,
            string channel,
            int cooldownHours = 24,
            DateTime? asOfUtc = null)
        {
            var nowUtc = EnsureUtc(asOfUtc ?? DateTime.UtcNow);
            var normalizedChannel = NormalizeChannel(channel);
            var lastNotification = await GetLastNotificationForIssueAsync(
                issueRecordId,
                notificationType,
                normalizedChannel);

            if (lastNotification == null)
            {
                return new NotificationEligibilityResult { CanCreate = true };
            }

            var lastCreatedUtc = EnsureUtc(lastNotification.CreatedAt);
            var sameLocalDate = lastCreatedUtc.ToLocalTime().Date == nowUtc.ToLocalTime().Date;
            var inCooldown = nowUtc - lastCreatedUtc < TimeSpan.FromHours(Math.Max(1, cooldownHours));

            if (sameLocalDate || inCooldown)
            {
                return new NotificationEligibilityResult
                {
                    CanCreate = false,
                    Reason = sameLocalDate
                        ? "A reminder already exists for this issue and channel today."
                        : $"A reminder already exists within the {Math.Max(1, cooldownHours)} hour cooldown.",
                    LastNotification = lastNotification
                };
            }

            return new NotificationEligibilityResult
            {
                CanCreate = true,
                LastNotification = lastNotification
            };
        }

        public async Task<int> CreateReservationAvailableNotificationsAsync(
            Reservation reservation,
            int? userId = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(reservation);
            if (reservation.Id <= 0)
            {
                throw new InvalidOperationException("A persisted reservation is required.");
            }

            var memberName = reservation.MemberType == MemberType.Student
                ? reservation.Student?.Name
                : reservation.FacultyStaff?.Name;
            var memberCode = reservation.MemberType == MemberType.Student
                ? reservation.Student?.RegistrationNumber
                : reservation.FacultyStaff?.PersonnelNumber;
            var email = reservation.MemberType == MemberType.Student
                ? reservation.Student?.Email
                : reservation.FacultyStaff?.Email;
            var bookTitle = reservation.BookMaster?.Title ?? "reserved library title";
            var subject = $"Reserved title available: {bookTitle}";
            var message =
                $"Your reservation {reservation.ReservationNumber} for '{bookTitle}' is available " +
                $"until {reservation.ExpiryDate.ToLocalTime():dd-MMM-yyyy}.";
            var created = 0;

            created += await AddReservationNotificationIfMissingAsync(
                reservation,
                "InApp",
                memberName,
                memberCode,
                email,
                subject,
                message,
                NotificationStatus.Pending,
                null,
                cancellationToken);
            if (!await IsCategoryEnabledAsync(NotificationType.ReservationAvailableReminder))
            {
                await _context.SaveChangesAsync(cancellationToken);
                return created;
            }

            created += await AddReservationNotificationIfMissingAsync(
                reservation,
                "Email",
                memberName,
                memberCode,
                email,
                subject,
                message,
                string.IsNullOrWhiteSpace(email)
                    ? NotificationStatus.Failed
                    : NotificationStatus.Pending,
                string.IsNullOrWhiteSpace(email)
                    ? "Recipient email is missing."
                    : "Email delivery pending.",
                cancellationToken);

            await _context.SaveChangesAsync(cancellationToken);
            if (created > 0)
            {
                await _logService.LogActivityAsync(
                    "Reservation Notifications Created",
                    $"{created} notification record(s) created for reservation {reservation.ReservationNumber}.",
                    userId);
            }

            return created;
        }

        private async Task<int> AddReservationNotificationIfMissingAsync(
            Reservation reservation,
            string channel,
            string? memberName,
            string? memberCode,
            string? email,
            string subject,
            string message,
            NotificationStatus status,
            string? failureReason,
            CancellationToken cancellationToken)
        {
            var key = $"reservation:{reservation.Id}:available:{channel.ToLowerInvariant()}";
            if (await _context.NotificationRecords
                .AnyAsync(item => item.DeduplicationKey == key, cancellationToken))
            {
                return 0;
            }

            _context.NotificationRecords.Add(new NotificationRecord
            {
                MemberType = reservation.MemberType,
                StudentId = reservation.StudentId,
                FacultyStaffId = reservation.FacultyStaffId,
                NotificationType = NotificationType.ReservationAvailableReminder,
                Channel = channel,
                RecipientName = memberName ?? string.Empty,
                RecipientCode = memberCode ?? string.Empty,
                RecipientEmail = string.IsNullOrWhiteSpace(email) ? null : email.Trim(),
                Subject = subject,
                Message = message,
                Status = status,
                FailureReason = failureReason,
                DeduplicationKey = key
            });
            return 1;
        }

        private static bool RequiresIssueRecord(NotificationType type) =>
            type is NotificationType.BeforeDueDateReminder
                or NotificationType.DueDateReminder
                or NotificationType.OverdueReminder
                or NotificationType.FinePendingReminder;

        /// <summary>Categories are on unless an administrator turned them off.</summary>
        private async Task<bool> IsCategoryEnabledAsync(NotificationType type)
        {
            var key = type switch
            {
                NotificationType.BeforeDueDateReminder or
                    NotificationType.DueDateReminder or
                    NotificationType.OverdueReminder => "OverdueNotificationsEnabled",
                NotificationType.FinePendingReminder => "FineNotificationsEnabled",
                NotificationType.ReservationAvailableReminder => "ReservationNotificationsEnabled",
                _ => null
            };
            if (key == null)
            {
                return true;
            }

            var value = await _context.SystemSettings
                .AsNoTracking()
                .Where(setting => setting.Key == key)
                .Select(setting => setting.Value)
                .FirstOrDefaultAsync();
            return !bool.TryParse(value, out var enabled) || enabled;
        }

        private static string NormalizeChannel(string channel)
        {
            if (channel.Equals("InApp", StringComparison.OrdinalIgnoreCase) ||
                channel.Equals("System", StringComparison.OrdinalIgnoreCase))
            {
                return "InApp";
            }

            if (channel.Equals("WhatsApp", StringComparison.OrdinalIgnoreCase))
            {
                return "WhatsApp";
            }

            if (channel.Equals("SMS", StringComparison.OrdinalIgnoreCase))
            {
                return "SMS";
            }

            return "Email";
        }

        private static string BuildDeduplicationKey(
            int issueRecordId,
            NotificationType notificationType,
            string channel,
            DateTime nowUtc)
        {
            return $"{issueRecordId}:{notificationType}:{channel}:{nowUtc.ToLocalTime():yyyyMMdd}";
        }

        private static DateTime EnsureUtc(DateTime value)
        {
            return value.Kind switch
            {
                DateTimeKind.Utc => value,
                DateTimeKind.Local => value.ToUniversalTime(),
                _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
            };
        }
    }
}
