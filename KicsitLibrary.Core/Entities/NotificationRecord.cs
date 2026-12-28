using System;
using KicsitLibrary.Core.Enums;

namespace KicsitLibrary.Core.Entities
{
    public class NotificationRecord : EntityBase
    {
        public int? IssueRecordId { get; set; }
        public virtual IssueRecord? IssueRecord { get; set; }

        public MemberType MemberType { get; set; } = MemberType.Student;
        
        public int? StudentId { get; set; }
        public virtual Student? Student { get; set; }
        
        public int? FacultyStaffId { get; set; }
        public virtual FacultyStaff? FacultyStaff { get; set; }
        
        public NotificationType NotificationType { get; set; } = NotificationType.OverdueReminder;
        public string Channel { get; set; } = "Email";
        public string RecipientName { get; set; } = string.Empty;
        public string RecipientCode { get; set; } = string.Empty;
        public string? RecipientEmail { get; set; }
        public string Subject { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public NotificationStatus Status { get; set; } = NotificationStatus.Pending;

        public int RetryCount { get; set; }
        public DateTime? LastAttemptAt { get; set; }
        public DateTime? SentAt { get; set; }
        public DateTime? ReadAt { get; set; }
        public string? FailureReason { get; set; }
        public string? DeduplicationKey { get; set; }

        /// <summary>Derived state for display and filtering. Not stored.</summary>
        public NotificationDeliveryState DeliveryState => ResolveDeliveryState();

        /// <summary>
        /// One time codes are never stored, so these records cannot be sent again.
        /// </summary>
        public bool ContainsWithheldContent =>
            NotificationType is NotificationType.TwoFactorOtp or NotificationType.PasswordReset;

        private NotificationDeliveryState ResolveDeliveryState()
        {
            if (Status == NotificationStatus.Sent)
            {
                return NotificationDeliveryState.Sent;
            }

            if (Channel == "Email" && string.IsNullOrWhiteSpace(RecipientEmail))
            {
                return NotificationDeliveryState.MissingEmail;
            }

            if (Channel == "Email" && FailureReason != null &&
                (FailureReason.StartsWith("Email notifications are disabled", StringComparison.OrdinalIgnoreCase) ||
                 FailureReason.StartsWith("Missing email setting", StringComparison.OrdinalIgnoreCase)))
            {
                return NotificationDeliveryState.SmtpNotConfigured;
            }

            if (Status == NotificationStatus.Failed)
            {
                return Channel == "Email" && RetryCount > 0 && !ContainsWithheldContent &&
                       FailureReason?.StartsWith("Maximum retry count", StringComparison.OrdinalIgnoreCase) != true
                    ? NotificationDeliveryState.RetryPending
                    : NotificationDeliveryState.Failed;
            }

            return Channel == "Email"
                ? NotificationDeliveryState.Queued
                : NotificationDeliveryState.Pending;
        }
    }
}
