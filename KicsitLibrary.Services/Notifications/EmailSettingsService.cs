using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using KicsitLibrary.Core;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Data;
using Microsoft.EntityFrameworkCore;

namespace KicsitLibrary.Services.Notifications
{
    public class EmailSettingsService : IEmailSettingsService
    {
        private readonly KicsitLibraryDbContext _context;

        public EmailSettingsService(KicsitLibraryDbContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public async Task<EmailTransportOptions> GetOptionsAsync()
        {
            var values = await _context.SystemSettings
                .AsNoTracking()
                .Where(setting => setting.Group == "Notifications")
                .ToDictionaryAsync(setting => setting.Key, setting => setting.Value);

            return new EmailTransportOptions
            {
                Host = Get(values, "SmtpHost").Trim(),
                Port = ParsePositiveInteger(Get(values, "SmtpPort"), 587),
                UseSsl = ParseBoolean(Get(values, "SmtpUseSsl"), true),
                User = Get(values, "SmtpUser").Trim(),
                Password = NormalizePassword(Get(values, "SmtpHost"), Get(values, "SmtpPassword")),
                FromEmail = Get(values, "SmtpFromEmail").Trim(),
                FromName = Get(values, "SmtpFromName", ProductBrand.Name),
                EmailNotificationEnabled = ParseBoolean(
                    Get(values, "EmailNotificationEnabled"),
                    false),
                MaxNotificationRetryCount = ParsePositiveInteger(
                    Get(values, "MaxNotificationRetryCount"),
                    3)
            };
        }

        public async Task<EmailSettingsValidationResult> ValidateAsync()
        {
            var options = await GetOptionsAsync();
            if (!options.EmailNotificationEnabled)
            {
                return Invalid(options, "Email notifications are disabled.");
            }

            var problem = DescribeProblem(options);
            if (problem != null)
            {
                return Invalid(options, problem);
            }

            return new EmailSettingsValidationResult
            {
                IsValid = true,
                IsEnabled = true,
                Message = "Email settings are configured.",
                Options = options
            };
        }

        /// <summary>Returns the first configuration problem, or null when delivery can be attempted.</summary>
        public static string? DescribeProblem(EmailTransportOptions options)
        {
            var missing = new List<string>();
            if (string.IsNullOrWhiteSpace(options.Host))
            {
                missing.Add("SMTP host");
            }
            if (string.IsNullOrWhiteSpace(options.User))
            {
                missing.Add("user name");
            }
            if (string.IsNullOrWhiteSpace(options.Password))
            {
                missing.Add("password");
            }
            if (string.IsNullOrWhiteSpace(options.FromEmail))
            {
                missing.Add("from email");
            }

            if (missing.Count > 0)
            {
                return $"Missing email setting(s): {string.Join(", ", missing)}.";
            }

            return options.FromEmail.Contains('@') && !options.FromEmail.Contains(' ')
                ? null
                : "Missing email setting(s): a valid sender address.";
        }

        private static EmailSettingsValidationResult Invalid(
            EmailTransportOptions options,
            string message)
        {
            return new EmailSettingsValidationResult
            {
                IsValid = false,
                IsEnabled = options.EmailNotificationEnabled,
                Message = message,
                Options = options
            };
        }

        /// <summary>Google shows app passwords in groups of four. The spaces are not part of the password.</summary>
        private static string NormalizePassword(string host, string password) =>
            host.Contains("gmail", StringComparison.OrdinalIgnoreCase)
                ? password.Replace(" ", string.Empty)
                : password;

        private static string Get(
            IReadOnlyDictionary<string, string> values,
            string key,
            string defaultValue = "")
        {
            return values.TryGetValue(key, out var value) ? value : defaultValue;
        }

        private static int ParsePositiveInteger(string value, int defaultValue)
        {
            return int.TryParse(value, out var parsed) && parsed > 0 ? parsed : defaultValue;
        }

        private static bool ParseBoolean(string value, bool defaultValue)
        {
            return bool.TryParse(value, out var parsed) ? parsed : defaultValue;
        }
    }
}
