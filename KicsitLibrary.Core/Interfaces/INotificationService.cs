using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Models;

namespace KicsitLibrary.Core.Interfaces
{
    public interface INotificationService
    {
        Task<NotificationCreateResult> CreateNotificationAsync(
            NotificationRecord notification,
            int cooldownHours = 24,
            int? userId = null);

        Task<IReadOnlyList<NotificationRecord>> GetNotificationsAsync();
        Task<IReadOnlyList<NotificationRecord>> GetPendingEmailNotificationsAsync();
        Task<NotificationDeliveryResult> SendNotificationAsync(
            int notificationId,
            int? userId = null,
            CancellationToken cancellationToken = default);

        Task<NotificationBatchDeliveryResult> SendPendingEmailNotificationsAsync(
            int? userId = null,
            CancellationToken cancellationToken = default);
        Task<NotificationDeliveryResult> RetryNotificationRecordAsync(int notificationId, int? userId = null);
        Task<EmailSettingsValidationResult> ValidateEmailSettingsAsync();
        Task<NotificationRecord> MarkAsReadAsync(int notificationId, int? userId = null);

        Task<NotificationRecord?> GetLastNotificationForIssueAsync(
            int issueRecordId,
            NotificationType notificationType,
            string channel);

        Task<NotificationEligibilityResult> CanCreateNotificationAsync(
            int issueRecordId,
            NotificationType notificationType,
            string channel,
            int cooldownHours = 24,
            DateTime? asOfUtc = null);

        /// <summary>
        /// Sends a message that contains a one time code at once. Only a redacted record is stored.
        /// </summary>
        Task<NotificationDeliveryResult> SendSensitiveEmailAsync(
            NotificationRecord record,
            string plainTextBody,
            string? htmlBody,
            int? userId = null,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Background delivery of queued emails and of failed emails whose retry delay has passed.
        /// Does nothing while email is disabled or not configured.
        /// </summary>
        Task<NotificationBatchDeliveryResult> ProcessAutomaticDeliveryAsync(
            CancellationToken cancellationToken = default);

        /// <summary>Tries every failed email that still has retry attempts left.</summary>
        Task<NotificationBatchDeliveryResult> RetryFailedEmailNotificationsAsync(
            int? userId = null,
            CancellationToken cancellationToken = default);

        Task<int> CreateReservationAvailableNotificationsAsync(
            Reservation reservation,
            int? userId = null,
            CancellationToken cancellationToken = default);
    }
}
