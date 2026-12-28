using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using KicsitLibrary.Core;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Helpers;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Data;
using Microsoft.EntityFrameworkCore;

namespace KicsitLibrary.Services.Notifications
{
    public sealed class EmailDiagnosticsService(
        KicsitLibraryDbContext context,
        IEmailSettingsService emailSettingsService,
        IEmailTransport emailTransport,
        IActivityLogService activityLogService,
        IAuthenticationService authenticationService) : IEmailDiagnosticsService
    {
        private const string LastTestKey = "SmtpLastTestAt";
        private const string LastSuccessKey = "SmtpLastSuccessAt";
        private const string LastErrorKey = "SmtpLastError";

        public async Task<EmailConnectionStatus> GetStatusAsync()
        {
            var values = await context.SystemSettings
                .AsNoTracking()
                .Where(setting => setting.Key == LastTestKey || setting.Key == LastSuccessKey || setting.Key == LastErrorKey)
                .ToDictionaryAsync(setting => setting.Key, setting => setting.Value);
            var options = await emailSettingsService.GetOptionsAsync();
            var problem = EmailSettingsService.DescribeProblem(options);
            var lastError = values.GetValueOrDefault(LastErrorKey, string.Empty);
            var lastTest = ParseDate(values.GetValueOrDefault(LastTestKey));
            var state = problem ??
                        (lastTest == null
                            ? "Settings are complete. Send a test email to confirm them."
                            : string.IsNullOrWhiteSpace(lastError)
                                ? "The last test email was accepted by the mail server."
                                : "The last test email failed.");
            if (problem == null && !options.EmailNotificationEnabled)
            {
                state += " Email delivery is currently turned off.";
            }

            return new EmailConnectionStatus
            {
                State = state,
                IsReady = problem == null && options.EmailNotificationEnabled && string.IsNullOrWhiteSpace(lastError),
                LastTestAt = lastTest,
                LastSuccessfulTestAt = ParseDate(values.GetValueOrDefault(LastSuccessKey)),
                LastError = lastError
            };
        }

        public async Task<EmailSettingsValidationResult> ValidateConfigurationAsync()
        {
            var options = await emailSettingsService.GetOptionsAsync();
            var problem = EmailSettingsService.DescribeProblem(options);
            return new EmailSettingsValidationResult
            {
                IsValid = problem == null,
                IsEnabled = options.EmailNotificationEnabled,
                Options = options,
                Message = problem ?? (options.EmailNotificationEnabled
                    ? "All SMTP settings are present. Send a test email to confirm delivery."
                    : "All SMTP settings are present, but email delivery is turned off.")
            };
        }

        public async Task<NotificationDeliveryResult> SendTestEmailAsync(
            string recipient,
            CancellationToken cancellationToken = default)
        {
            var user = authenticationService.CurrentUser;
            if (user == null ||
                !await authenticationService.VerifyUserPermissionAsync(user.Id, Permissions.ManageSystem))
            {
                return new NotificationDeliveryResult { Message = "Only an administrator can send a test email." };
            }

            if (!LibraryValidator.IsEmailValid(recipient))
            {
                return new NotificationDeliveryResult { Message = "Enter a valid address for the test email." };
            }

            var validation = await ValidateConfigurationAsync();
            if (!validation.IsValid)
            {
                return new NotificationDeliveryResult { Message = validation.Message };
            }

            var options = validation.Options;
            var result = await emailTransport.SendAsync(
                new EmailMessage
                {
                    ToEmail = recipient.Trim(),
                    ToName = user.FullName,
                    Subject = $"{ProductBrand.Name} test email",
                    PlainTextBody =
                        $"This message confirms that {ProductBrand.Name} can send email.\n\nSent on {DateTime.Now:dd-MMM-yyyy hh:mm tt}.",
                    FromEmail = options.FromEmail,
                    FromName = options.FromName
                },
                options,
                cancellationToken);

            var now = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
            var error = result.Succeeded
                ? string.Empty
                : Redact(result.FailureReason ?? "The mail server did not accept the message.", options);
            await SaveAsync(LastTestKey, now);
            await SaveAsync(LastErrorKey, error);
            if (result.Succeeded)
            {
                await SaveAsync(LastSuccessKey, now);
            }

            await context.SaveChangesAsync(CancellationToken.None);
            await activityLogService.LogActivityAsync(
                result.Succeeded ? "Test Email Sent" : "Test Email Failed",
                result.Succeeded ? "The mail server accepted a test email." : error,
                user.Id);
            return new NotificationDeliveryResult
            {
                Succeeded = result.Succeeded,
                Attempted = true,
                Message = result.Succeeded
                    ? $"The mail server accepted the test email for {recipient.Trim()}."
                    : $"The test email was not sent. {error}"
            };
        }

        private async Task SaveAsync(string key, string value)
        {
            var setting = await context.SystemSettings.FirstOrDefaultAsync(item => item.Key == key);
            if (setting == null)
            {
                setting = new SystemSettings { Key = key, Group = "Notifications", Description = "Email test result" };
                context.SystemSettings.Add(setting);
            }

            setting.Value = value;
        }

        private static string Redact(string reason, EmailTransportOptions options)
        {
            foreach (var secret in new[] { options.Password, options.User }.Where(item => !string.IsNullOrEmpty(item)))
            {
                reason = reason.Replace(secret, "[REDACTED]", StringComparison.Ordinal);
            }

            return reason;
        }

        private static DateTime? ParseDate(string? value) =>
            DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
                ? parsed.ToLocalTime()
                : null;
    }
}
