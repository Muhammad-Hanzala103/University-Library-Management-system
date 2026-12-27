using System;
using System.Threading;
using System.Threading.Tasks;
using KicsitLibrary.Core.Models;

namespace KicsitLibrary.Core.Interfaces
{
    public sealed class EmailConnectionStatus
    {
        public string State { get; init; } = string.Empty;
        public bool IsReady { get; init; }
        public DateTime? LastTestAt { get; init; }
        public DateTime? LastSuccessfulTestAt { get; init; }
        public string LastError { get; init; } = string.Empty;
    }

    /// <summary>Checks the saved SMTP settings with a real delivery.</summary>
    public interface IEmailDiagnosticsService
    {
        Task<EmailConnectionStatus> GetStatusAsync();
        Task<EmailSettingsValidationResult> ValidateConfigurationAsync();
        Task<NotificationDeliveryResult> SendTestEmailAsync(
            string recipient,
            CancellationToken cancellationToken = default);
    }
}
