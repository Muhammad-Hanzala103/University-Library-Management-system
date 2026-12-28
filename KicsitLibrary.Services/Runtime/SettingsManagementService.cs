using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Helpers;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Data;

namespace KicsitLibrary.Services
{
    public sealed class SettingsManagementService : ISettingsManagementService
    {
        private readonly KicsitLibraryDbContext _context;
        private readonly IAuthenticationService _authService;
        private readonly IActivityLogService _activityLogService;
        private readonly IRuntimePathService _runtimePathService;

        // Settings that require application restart
        private static readonly HashSet<string> RestartRequiredKeys = new()
        {
            "UseReleaseDataRoot",
            "RuntimeDataRoot",
            "RuntimeStorageMode",
            "DatabaseFileName"
        };

        // Each setting belongs to exactly one section. The order here is the order on screen.
        private static readonly Dictionary<string, string[]> CategoryMappings = new()
        {
            ["General"] = new[] { "InstituteName", "InstituteAddress", "LibraryName", "ApplicationDisplayName", "StudentIssueLimit", "FacultyIssueLimit", "StaffIssueLimit", "DefaultIssueDays", "FacultyIssueDays", "MaximumRenewals", "FinePerDay", "LostDamageSurcharge", "ReservationExpiryDays", "PendingReservationDays", "RequireStandardNumber", "NewArrivalMonths", "DepartmentList", "ProgramList" },
            ["Email SMTP"] = new[] { "EmailNotificationEnabled", "SmtpHost", "SmtpPort", "SmtpUseSsl", "SmtpUser", "SmtpPassword", "SmtpFromEmail", "SmtpFromName" },
            ["Notifications"] = new[] { "OverdueNotificationsEnabled", "ReservationNotificationsEnabled", "FineNotificationsEnabled", "LoginNotificationsEnabled", "NotificationCooldownHours", "MaxNotificationRetryCount" },
            ["SMS and WhatsApp"] = new[] { "SmsNotificationEnabled", "WhatsAppNotificationEnabled", "SmsTwilioAccountSid", "SmsTwilioAuthToken", "SmsTwilioFromNumber", "WhatsAppTwilioFromNumber" },
            ["Scheduler"] = new[] { "OverdueSchedulerEnabled", "OverdueSchedulerRunOnStartup", "OverdueSchedulerIntervalMinutes", "OverdueSchedulerSendPendingEmails", "ReservationWorkerEnabled", "ReservationWorkerIntervalMinutes", "FineReminderWorkerEnabled", "FineReminderIntervalHours" },
            ["Backups"] = new[] { "BackupDefaultFolder", "BackupVerifyAfterCreation", "BackupCompressionEnabled", "BackupRetentionDays", "AutomaticBackupEnabled", "AutomaticBackupIntervalHours", "AutomaticBackupRetentionEnabled", "AutomaticBackupRetentionDays" },
            ["Security"] = new[] { "MaxFailedLoginAttempts", "LoginLockoutMinutes", "SingleInstanceMode", "CriticalOperationLockTimeoutSeconds", "LockFileRetentionMinutes" },
            ["Authentication"] = new[] { "AllowAccountRequests" },
            ["Two Factor Authentication"] = new[] { "TwoFactorEnabled", "TwoFactorRequiredForAdministrators", "OtpExpiryMinutes", "OtpMaxAttempts", "OtpResendCooldownSeconds" },
            ["External Login"] = new[] { "MicrosoftLoginEnabled", "MicrosoftClientId", "MicrosoftTenantId", "GoogleLoginEnabled", "GoogleClientId", "GoogleClientSecret" },
            ["UI Preferences"] = new[] { "UiAnimationsEnabled", "UiSidebarCompact", "ShowHelpfulHints" },
            ["Reports"] = new[] { "ReportHeader", "ReportFooter" },
            ["Documents"] = new[] { "DocumentStorageRoot", "DocumentMaxFileSizeMb", "DocumentAllowedExtensions" },
            ["Runtime Paths"] = new[] { "RuntimeDataRoot", "RuntimeStorageMode", "UseReleaseDataRoot", "DatabaseFileName", "DocumentsFolderName", "BackupsFolderName", "ReportsFolderName", "CertificatesFolderName", "RestoreStagingFolderName", "LogsFolderName", "TempFolderName", "LocksFolderName" }
        };

        private static readonly Dictionary<string, string> DisplayNames = new()
        {
            ["InstituteName"] = "Organization name",
            ["InstituteAddress"] = "Organization address",
            ["LibraryName"] = "Library name",
            ["ApplicationDisplayName"] = "Application display name",
            ["StudentIssueLimit"] = "Student borrowing limit",
            ["FacultyIssueLimit"] = "Faculty borrowing limit",
            ["StaffIssueLimit"] = "Staff borrowing limit",
            ["DefaultIssueDays"] = "Loan period for students (days)",
            ["FacultyIssueDays"] = "Loan period for faculty and staff (days)",
            ["MaximumRenewals"] = "Renewals allowed per loan",
            ["FinePerDay"] = "Overdue fine per day (Rs.)",
            ["LostDamageSurcharge"] = "Lost or damaged surcharge (Rs.)",
            ["ReservationExpiryDays"] = "Pickup period for a ready reservation (days)",
            ["PendingReservationDays"] = "Waiting period for a reservation (days)",
            ["RequireStandardNumber"] = "Require ISBN or ISSN for new material",
            ["NewArrivalMonths"] = "Months a title counts as a new arrival",
            ["DepartmentList"] = "Departments",
            ["ProgramList"] = "Degree programs",
            ["EmailNotificationEnabled"] = "Turn on email delivery",
            ["SmtpHost"] = "SMTP host",
            ["SmtpPort"] = "Port",
            ["SmtpUseSsl"] = "Use SSL or STARTTLS",
            ["SmtpUser"] = "User name",
            ["SmtpPassword"] = "Password or app password",
            ["SmtpFromEmail"] = "From email",
            ["SmtpFromName"] = "From name",
            ["OverdueNotificationsEnabled"] = "Overdue emails",
            ["ReservationNotificationsEnabled"] = "Reservation emails",
            ["FineNotificationsEnabled"] = "Fine emails",
            ["LoginNotificationsEnabled"] = "Email me about new sign ins",
            ["NotificationCooldownHours"] = "Hours between reminders for the same item",
            ["MaxNotificationRetryCount"] = "Maximum delivery attempts",
            ["SmsNotificationEnabled"] = "Turn on SMS delivery",
            ["WhatsAppNotificationEnabled"] = "Turn on WhatsApp delivery",
            ["SmsTwilioAccountSid"] = "Twilio account SID",
            ["SmsTwilioAuthToken"] = "Twilio auth token",
            ["SmsTwilioFromNumber"] = "SMS sender number",
            ["WhatsAppTwilioFromNumber"] = "WhatsApp sender number",
            ["OverdueSchedulerEnabled"] = "Overdue scheduler",
            ["OverdueSchedulerRunOnStartup"] = "Run overdue check after start",
            ["OverdueSchedulerIntervalMinutes"] = "Overdue check interval (minutes)",
            ["OverdueSchedulerSendPendingEmails"] = "Send emails during the overdue run",
            ["ReservationWorkerEnabled"] = "Reservation worker",
            ["ReservationWorkerIntervalMinutes"] = "Reservation check interval (minutes)",
            ["FineReminderWorkerEnabled"] = "Fine reminder worker",
            ["FineReminderIntervalHours"] = "Fine reminder interval (hours)",
            ["MaxFailedLoginAttempts"] = "Wrong passwords before lockout",
            ["LoginLockoutMinutes"] = "Lockout time (minutes)",
            ["SingleInstanceMode"] = "Allow only one running copy",
            ["AllowAccountRequests"] = "Allow new account requests from the login screen",
            ["TwoFactorEnabled"] = "Allow two factor authentication",
            ["TwoFactorRequiredForAdministrators"] = "Require it for administrators",
            ["OtpExpiryMinutes"] = "Code validity (minutes)",
            ["OtpMaxAttempts"] = "Wrong codes allowed",
            ["OtpResendCooldownSeconds"] = "Wait before a new code (seconds)",
            ["MicrosoftLoginEnabled"] = "Microsoft sign in",
            ["MicrosoftClientId"] = "Microsoft application (client) ID",
            ["MicrosoftTenantId"] = "Microsoft tenant ID",
            ["GoogleLoginEnabled"] = "Google sign in",
            ["GoogleClientId"] = "Google desktop client ID",
            ["GoogleClientSecret"] = "Google client secret",
            ["UiAnimationsEnabled"] = "Animations",
            ["UiSidebarCompact"] = "Start with a compact sidebar",
            ["ShowHelpfulHints"] = "Helpful hints"
        };

        // Default values for settings (used when not found or needs reset)
        private static readonly Dictionary<string, string> DefaultValues = new()
        {
            ["LibraryName"] = "Central Library",
            ["ApplicationDisplayName"] = "Ilm-o-Kutub System",
            ["FinePerDay"] = "10",
            ["LostDamageSurcharge"] = "200",
            ["StudentIssueLimit"] = "3",
            ["FacultyIssueLimit"] = "10",
            ["StaffIssueLimit"] = "5",
            ["DefaultIssueDays"] = "14",
            ["FacultyIssueDays"] = "30",
            ["MaximumRenewals"] = "2",
            ["ReservationExpiryDays"] = "7",
            ["RequireStandardNumber"] = "True",
            ["NewArrivalMonths"] = "5",
            ["DepartmentList"] = LibraryValidator.DefaultDepartments,
            ["ProgramList"] = LibraryValidator.DefaultPrograms,
            ["PendingReservationDays"] = "60",
            ["SmtpHost"] = "",
            ["SmtpPort"] = "587",
            ["SmtpUseSsl"] = "True",
            ["SmtpUser"] = "",
            ["SmtpPassword"] = "",
            ["SmtpFromEmail"] = "",
            ["SmtpFromName"] = "Ilm-o-Kutub System",
            ["EmailNotificationEnabled"] = "False",
            ["OverdueNotificationsEnabled"] = "True",
            ["ReservationNotificationsEnabled"] = "True",
            ["FineNotificationsEnabled"] = "True",
            ["LoginNotificationsEnabled"] = "False",
            ["SmsNotificationEnabled"] = "False",
            ["WhatsAppNotificationEnabled"] = "False",
            ["BackupDefaultFolder"] = "",
            ["BackupVerifyAfterCreation"] = "True",
            ["BackupCompressionEnabled"] = "False",
            ["AutomaticBackupEnabled"] = "False",
            ["AutomaticBackupIntervalHours"] = "24",
            ["AutomaticBackupRetentionEnabled"] = "False",
            ["AutomaticBackupRetentionDays"] = "30",
            ["BackupRetentionDays"] = "30",
            ["SingleInstanceMode"] = "True",
            ["CriticalOperationLockTimeoutSeconds"] = "15",
            ["LockFileRetentionMinutes"] = "120",
            ["MaxFailedLoginAttempts"] = "5",
            ["LoginLockoutMinutes"] = "15",
            ["AllowAccountRequests"] = "True",
            ["TwoFactorEnabled"] = "True",
            ["TwoFactorRequiredForAdministrators"] = "False",
            ["OtpExpiryMinutes"] = "5",
            ["OtpMaxAttempts"] = "3",
            ["OtpResendCooldownSeconds"] = "60",
            ["MicrosoftLoginEnabled"] = "False",
            ["GoogleLoginEnabled"] = "False",
            ["DocumentMaxFileSizeMb"] = "25",
            ["DocumentAllowedExtensions"] = ".pdf,.docx,.xlsx,.jpg,.jpeg,.png",
            ["UseReleaseDataRoot"] = "False",
            ["RuntimeStorageMode"] = "Development",
            ["DatabaseFileName"] = "KicsitLibrary.db",
            ["UiAnimationsEnabled"] = "True",
            ["UiSidebarCompact"] = "False",
            ["ShowHelpfulHints"] = "True",
            ["OverdueSchedulerEnabled"] = "False",
            ["OverdueSchedulerRunOnStartup"] = "False",
            ["OverdueSchedulerIntervalMinutes"] = "60",
            ["OverdueSchedulerSendPendingEmails"] = "False",
            ["ReservationWorkerEnabled"] = "True",
            ["ReservationWorkerIntervalMinutes"] = "15",
            ["FineReminderWorkerEnabled"] = "False",
            ["FineReminderIntervalHours"] = "24",
            ["MaxNotificationRetryCount"] = "3",
            ["NotificationCooldownHours"] = "24"
        };

        // Whole number settings with their allowed range
        private static readonly Dictionary<string, (int Minimum, int Maximum, string Message)> IntegerRules = new()
        {
            ["SmtpPort"] = (1, 65535, "SMTP port must be between 1 and 65535"),
            ["AutomaticBackupIntervalHours"] = (1, 8760, "Backup interval must be between 1 and 8760 hours"),
            ["AutomaticBackupRetentionDays"] = (1, 3650, "Retention days must be between 1 and 3650"),
            ["BackupRetentionDays"] = (1, 3650, "Retention days must be between 1 and 3650"),
            ["DocumentMaxFileSizeMb"] = (1, 500, "Document size must be between 1 and 500 MB"),
            ["CriticalOperationLockTimeoutSeconds"] = (1, 300, "Lock timeout must be between 1 and 300 seconds"),
            ["LockFileRetentionMinutes"] = (5, 10080, "Lock retention must be between 5 and 10080 minutes"),
            ["OverdueSchedulerIntervalMinutes"] = (5, 10080, "Scheduler interval must be between 5 and 10080 minutes"),
            ["ReservationWorkerIntervalMinutes"] = (1, 1440, "Reservation check interval must be between 1 and 1440 minutes"),
            ["FineReminderIntervalHours"] = (1, 720, "Fine reminder interval must be between 1 and 720 hours"),
            ["NotificationCooldownHours"] = (1, 720, "Cooldown hours must be between 1 and 720"),
            ["MaxNotificationRetryCount"] = (1, 10, "Delivery attempts must be between 1 and 10"),
            ["StudentIssueLimit"] = (1, 100, "Issue limit must be between 1 and 100"),
            ["FacultyIssueLimit"] = (1, 100, "Issue limit must be between 1 and 100"),
            ["StaffIssueLimit"] = (1, 100, "Issue limit must be between 1 and 100"),
            ["DefaultIssueDays"] = (1, 365, "Issue days must be between 1 and 365"),
            ["FacultyIssueDays"] = (1, 365, "Issue days must be between 1 and 365"),
            ["NewArrivalMonths"] = (1, 36, "Months must be between 1 and 36"),
            ["MaximumRenewals"] = (0, 20, "Renewals must be between 0 and 20"),
            ["ReservationExpiryDays"] = (1, 90, "Expiry days must be between 1 and 90"),
            ["PendingReservationDays"] = (1, 365, "Waiting days must be between 1 and 365"),
            ["MaxFailedLoginAttempts"] = (3, 20, "Allowed attempts must be between 3 and 20"),
            ["LoginLockoutMinutes"] = (1, 1440, "Lockout time must be between 1 and 1440 minutes"),
            ["OtpExpiryMinutes"] = (1, 30, "Code validity must be between 1 and 30 minutes"),
            ["OtpMaxAttempts"] = (1, 10, "Allowed codes must be between 1 and 10"),
            ["OtpResendCooldownSeconds"] = (15, 600, "The wait must be between 15 and 600 seconds")
        };

        public SettingsManagementService(
            KicsitLibraryDbContext context,
            IAuthenticationService authService,
            IActivityLogService activityLogService,
            IRuntimePathService runtimePathService)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));
            _activityLogService = activityLogService ?? throw new ArgumentNullException(nameof(activityLogService));
            _runtimePathService = runtimePathService ?? throw new ArgumentNullException(nameof(runtimePathService));
        }

        public async Task<List<SettingsItemView>> GetSettingsAsync(CancellationToken cancellationToken = default)
        {
            var settings = await _context.SystemSettings
                .AsNoTracking()
                .Where(s => !s.IsDeleted)
                .ToListAsync(cancellationToken);

            return settings.Select(s => MapToView(s)).ToList();
        }

        public async Task<List<SettingsItemView>> GetSettingsByCategoryAsync(string category, CancellationToken cancellationToken = default)
        {
            if (!CategoryMappings.TryGetValue(category, out var keys))
                return new();

            var settings = await _context.SystemSettings
                .AsNoTracking()
                .Where(s => !s.IsDeleted && keys.Contains(s.Key))
                .ToListAsync(cancellationToken);

            return settings.Select(s => MapToView(s)).ToList();
        }

        public async Task<SettingsItemView?> GetSettingDetailsAsync(string key, CancellationToken cancellationToken = default)
        {
            var setting = await _context.SystemSettings
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.Key == key && !s.IsDeleted, cancellationToken);

            return setting != null ? MapToView(setting) : null;
        }

        public async Task<SettingsUpdateResult> UpdateSettingAsync(SettingsUpdateRequest request, CancellationToken cancellationToken = default)
        {
            // Authorization check
            if (_authService.CurrentUser == null)
            {
                return new()
                {
                    Succeeded = false,
                    Key = request.Key,
                    ErrorMessage = "Not authenticated"
                };
            }

            var hasPermission = await _authService.VerifyUserPermissionAsync(_authService.CurrentUser.Id, "MANAGE_SYSTEM");
            var isSuperAdmin = _authService.CurrentUser.UserRoles?.Any(ur => ur.Role.Name == "Super Admin") ?? false;
            if (!hasPermission && !isSuperAdmin)
            {
                await _activityLogService.LogActivityAsync(
                    "Settings Update Unauthorized",
                    $"User attempted to update setting '{request.Key}' without permission");
                return new()
                {
                    Succeeded = false,
                    Key = request.Key,
                    ErrorMessage = "Insufficient permissions to update settings"
                };
            }

            // Validation
            var validation = await ValidateSettingAsync(request.Key, request.NewValue, cancellationToken);
            if (!validation.IsValid)
            {
                return new()
                {
                    Succeeded = false,
                    Key = request.Key,
                    ErrorMessage = validation.ErrorMessage,
                    RequiresRestart = RestartRequiredKeys.Contains(request.Key)
                };
            }

            // Get current setting
            var setting = await _context.SystemSettings
                .FirstOrDefaultAsync(s => s.Key == request.Key && !s.IsDeleted, cancellationToken);

            if (setting == null)
            {
                return new()
                {
                    Succeeded = false,
                    Key = request.Key,
                    ErrorMessage = $"Setting '{request.Key}' not found"
                };
            }

            var oldValue = setting.Value;
            var oldValueMasked = MaskSensitiveValue(request.Key, oldValue);
            var newValueMasked = MaskSensitiveValue(request.Key, request.NewValue);

            // Update
            setting.Value = request.NewValue;
            setting.UpdatedAt = DateTime.UtcNow;
            setting.UpdatedByUserId = _authService.CurrentUser.Id;

            await _context.SaveChangesAsync(cancellationToken);

            if (request.Key is "DepartmentList" or "ProgramList")
            {
                LibraryValidator.UseLists(
                    request.Key == "ProgramList" ? request.NewValue : null,
                    request.Key == "DepartmentList" ? request.NewValue : null);
            }

            // Log activity
            var logDetail = $"Updated setting '{request.Key}' from '{oldValueMasked}' to '{newValueMasked}'";
            if (!string.IsNullOrEmpty(request.Reason))
                logDetail += $". Reason: {request.Reason}";

            await _activityLogService.LogActivityAsync("Settings Updated", logDetail, _authService.CurrentUser.Id);

            return new()
            {
                Succeeded = true,
                Key = request.Key,
                OldValueMasked = oldValueMasked,
                NewValueMasked = newValueMasked,
                RequiresRestart = RestartRequiredKeys.Contains(request.Key),
                Message = RestartRequiredKeys.Contains(request.Key)
                    ? "Setting updated. Application restart is required for this change to take effect."
                    : "Setting updated successfully."
            };
        }

        public async Task<SettingsUpdateResult> ResetSettingToDefaultAsync(string key, int? userId, string? reason, CancellationToken cancellationToken = default)
        {
            if (!DefaultValues.TryGetValue(key, out var defaultValue))
            {
                return new()
                {
                    Succeeded = false,
                    Key = key,
                    ErrorMessage = $"No default value defined for setting '{key}'"
                };
            }

            return await UpdateSettingAsync(
                new SettingsUpdateRequest
                {
                    Key = key,
                    NewValue = defaultValue,
                    RequestedByUserId = userId,
                    Reason = $"Reset to default. {reason}"
                },
                cancellationToken);
        }

        public Task<SettingsValidationResult> ValidateSettingAsync(string key, string value, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Validate(key, value ?? string.Empty));
        }

        private static SettingsValidationResult Validate(string key, string value)
        {
            if (DetermineDataType(key) == "Boolean")
            {
                return ValidateBoolean(value);
            }

            if (IntegerRules.TryGetValue(key, out var rule))
            {
                return ValidateInteger(value, rule.Minimum, rule.Maximum, rule.Message);
            }

            return key switch
            {
                "DocumentAllowedExtensions" => ValidateExtensions(value),
                "DatabaseFileName" => ValidateDatabaseFileName(value),
                "FinePerDay" => ValidateDecimal(value, 0, 10000, "Fine per day must be between 0 and 10000"),
                "LostDamageSurcharge" => ValidateDecimal(value, 0, 100000, "Surcharge must be between 0 and 100000"),
                "RuntimeDataRoot" => ValidateRuntimePath(value),
                "RuntimeStorageMode" => Require(value is "Development" or "Release", "Choose Development or Release"),
                "SmtpFromEmail" => Require(
                    value.Length == 0 || LibraryValidator.IsEmailValid(value),
                    "Enter a valid sender address, for example library@example.com"),
                "DepartmentList" or "ProgramList" => Require(
                    LibraryValidator.SplitList(value) is { Count: > 0 } list && list.All(item => item.Length <= 80),
                    "Write at least one name. Separate the names with commas"),
                "SmtpHost" => Require(!value.Trim().Contains(' '), "The host name cannot contain spaces"),
                "InstituteName" or "LibraryName" or "ApplicationDisplayName" => Require(
                    !string.IsNullOrWhiteSpace(value) && value.Length <= 200,
                    "Enter a name of up to 200 characters"),
                "MicrosoftClientId" => Require(
                    value.Length == 0 || Guid.TryParse(value, out _),
                    "The Microsoft client ID must look like 00000000-0000-0000-0000-000000000000"),
                "MicrosoftTenantId" => Require(
                    value.Trim().ToLowerInvariant() is not ("common" or "organizations" or "consumers"),
                    "Use the tenant ID of the institution. Shared tenants cannot be trusted for account matching"),
                "GoogleClientId" => Require(
                    value.Length == 0 || value.Trim().EndsWith(".apps.googleusercontent.com", StringComparison.OrdinalIgnoreCase),
                    "The Google client ID must end with .apps.googleusercontent.com"),
                _ => new SettingsValidationResult { IsValid = true }
            };
        }

        private static SettingsValidationResult Require(bool isValid, string message) =>
            new() { IsValid = isValid, ErrorMessage = isValid ? null : message };

        public async Task<SettingsExportResult> ExportSettingsSnapshotAsync(int? userId, CancellationToken cancellationToken = default)
        {
            try
            {
                var settings = await GetSettingsAsync(cancellationToken);
                var exportData = new
                {
                    ExportDate = DateTime.UtcNow,
                    ProductName = "Ilm-o-Kutub System",
                    Settings = settings.Where(s => !IsSettingSensitive(s.Key)).ToList()
                };

                var json = JsonSerializer.Serialize(exportData, new JsonSerializerOptions { WriteIndented = true });

                var reportRoot = await _runtimePathService.GetReportExportRootAsync(cancellationToken);
                var exportFolder = Path.Combine(
                    string.IsNullOrWhiteSpace(reportRoot) ? Path.GetTempPath() : reportRoot,
                    "Settings Exports");
                Directory.CreateDirectory(exportFolder);

                var fileName = $"Settings_Snapshot_{DateTime.UtcNow:yyyyMMdd_HHmmss}.json";
                var filePath = Path.Combine(exportFolder, fileName);

                await File.WriteAllTextAsync(filePath, json, cancellationToken);

                if (userId.HasValue)
                {
                    await _activityLogService.LogActivityAsync(
                        "Settings Exported",
                        $"Settings snapshot exported to {fileName}",
                        userId.Value);
                }

                return new()
                {
                    Succeeded = true,
                    FilePath = filePath
                };
            }
            catch (Exception ex)
            {
                return new()
                {
                    Succeeded = false,
                    ErrorMessage = $"Failed to export settings: {ex.Message}"
                };
            }
        }

        public async Task<List<SettingsAuditItem>> GetSettingsAuditAsync(string? filterKey = null, CancellationToken cancellationToken = default)
        {
            var logs = await _context.ActivityLogs
                .AsNoTracking()
                .Where(l => l.Action == "Settings Updated" && (filterKey == null || l.Detail.Contains(filterKey)))
                .OrderByDescending(l => l.CreatedAt)
                .Include(l => l.User)
                .Take(100)
                .ToListAsync(cancellationToken);

            return logs.Select(l => new SettingsAuditItem
            {
                Id = l.Id,
                SettingKey = ExtractSettingKeyFromDetail(l.Detail),
                ChangedAt = l.CreatedAt,
                ChangedBy = l.User?.FullName ?? "System",
                ValueWasMasked = true
            }).ToList();
        }

        public async Task<List<SettingsCategoryItem>> GetSettingsCategoriesAsync(CancellationToken cancellationToken = default)
        {
            var allSettings = await GetSettingsAsync(cancellationToken);
            var categories = new List<SettingsCategoryItem>();

            foreach (var (categoryName, keys) in CategoryMappings)
            {
                var categorySettings = allSettings
                    .Where(s => keys.Contains(s.Key))
                    .OrderBy(s => Array.IndexOf(keys, s.Key))
                    .ToList();

                if (categorySettings.Count > 0)
                {
                    categories.Add(new SettingsCategoryItem
                    {
                        Name = categoryName,
                        Settings = categorySettings
                    });
                }
            }

            return categories;
        }

        public string? GetDefaultValue(string key) =>
            DefaultValues.TryGetValue(key, out var value) ? value : null;

        public bool DoesSettingRequireRestart(string key) =>
            RestartRequiredKeys.Contains(key);

        public bool IsSettingSensitive(string key) =>
            SystemSettings.IsSensitive(key);

        #region Private Helpers

        private SettingsItemView MapToView(SystemSettings setting)
        {
            var category = CategoryMappings.FirstOrDefault(kvp => kvp.Value.Contains(setting.Key)).Key ?? "Other";
            var isSensitive = IsSettingSensitive(setting.Key);
            var maskedValue = MaskSensitiveValue(setting.Key, setting.Value);

            return new SettingsItemView
            {
                Key = setting.Key,
                DisplayName = HumanizeKey(setting.Key),
                Category = category,
                // Older databases still describe the password as a development placeholder.
                Description = setting.Key == "SmtpPassword"
                    ? "Stored encrypted and never shown again"
                    : setting.Description,
                // Stored credentials never leave the service, not even to the settings screen.
                Value = isSensitive ? string.Empty : setting.Value,
                HasValue = !string.IsNullOrEmpty(setting.Value),
                MaskedValue = maskedValue,
                DefaultValue = GetDefaultValue(setting.Key) ?? string.Empty,
                DataType = DetermineDataType(setting.Key),
                IsSensitive = isSensitive,
                IsEditable = true,
                RequiresRestart = DoesSettingRequireRestart(setting.Key),
                UpdatedAt = setting.UpdatedAt,
                UpdatedBy = setting.UpdatedByUser?.FullName
            };
        }

        private string MaskSensitiveValue(string key, string value) =>
            IsSettingSensitive(key) && !string.IsNullOrEmpty(value)
                ? "***"
                : value;

        private string HumanizeKey(string key)
        {
            if (DisplayNames.TryGetValue(key, out var displayName))
            {
                return displayName;
            }

            var result = System.Text.RegularExpressions.Regex.Replace(key, "([a-z])([A-Z])", "$1 $2");
            return System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(result);
        }

        private static string DetermineDataType(string key)
        {
            if (IntegerRules.ContainsKey(key))
            {
                return "Integer";
            }

            if (key is "FinePerDay" or "LostDamageSurcharge")
            {
                return "Decimal";
            }

            return key is "DocumentAllowPhysicalDelete" or "UseReleaseDataRoot" ||
                   (DefaultValues.TryGetValue(key, out var value) && bool.TryParse(value, out _))
                ? "Boolean"
                : "String";
        }

        private static SettingsValidationResult ValidateInteger(string value, int min, int max, string errorMessage)
        {
            if (!int.TryParse(value, out var intValue))
                return new() { IsValid = false, ErrorMessage = $"{errorMessage}" };
            if (intValue < min || intValue > max)
                return new() { IsValid = false, ErrorMessage = errorMessage };
            return new() { IsValid = true };
        }

        private static SettingsValidationResult ValidateDecimal(string value, decimal min, decimal max, string errorMessage)
        {
            if (!decimal.TryParse(value, CultureInfo.InvariantCulture, out var decValue))
                return new() { IsValid = false, ErrorMessage = "Must be a valid decimal number" };
            if (decValue < min || decValue > max)
                return new() { IsValid = false, ErrorMessage = errorMessage };
            return new() { IsValid = true };
        }

        private static SettingsValidationResult ValidateBoolean(string value)
        {
            if (!bool.TryParse(value, out _))
                return new() { IsValid = false, ErrorMessage = "Value must be 'True' or 'False'" };
            return new() { IsValid = true };
        }

        private static SettingsValidationResult ValidateExtensions(string value)
        {
            if (string.IsNullOrEmpty(value))
                return new() { IsValid = false, ErrorMessage = "At least one extension must be allowed" };

            var extensions = value.Split(',').Select(e => e.Trim());
            var dangerousExts = new[] { ".exe", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".msi", ".dll", ".sys", ".scr", ".com", ".jar" };
            foreach (var ext in extensions)
            {
                if (!ext.StartsWith("."))
                    return new() { IsValid = false, ErrorMessage = "All extensions must start with a dot (.)" };

                if (dangerousExts.Contains(ext.ToLower()))
                    return new() { IsValid = false, ErrorMessage = $"Extension '{ext}' is not allowed for security reasons" };
            }
            return new() { IsValid = true };
        }

        private static SettingsValidationResult ValidateDatabaseFileName(string value)
        {
            if (string.IsNullOrEmpty(value))
                return new() { IsValid = false, ErrorMessage = "Database file name cannot be empty" };
            if (value.Contains("/") || value.Contains("\\") || value.Contains(":"))
                return new() { IsValid = false, ErrorMessage = "Database file name cannot contain path separators" };
            if (!value.EndsWith(".db") && !value.EndsWith(".sqlite") && !value.EndsWith(".sqlite3"))
                return new() { IsValid = false, ErrorMessage = "Database file must have .db or .sqlite extension" };
            return new() { IsValid = true };
        }

        private static SettingsValidationResult ValidateRuntimePath(string value)
        {
            if (string.IsNullOrEmpty(value))
                return new() { IsValid = true }; // Empty is allowed (uses default)

            // Basic checks
            if (value.Contains(".."))
                return new() { IsValid = false, ErrorMessage = "Path cannot contain directory traversal sequences (..)" };

            // Try to parse as path
            try
            {
                var path = Path.GetFullPath(value);
                return new() { IsValid = true };
            }
            catch
            {
                return new() { IsValid = false, ErrorMessage = "Invalid path format" };
            }
        }

        private string ExtractSettingKeyFromDetail(string detail)
        {
            var match = System.Text.RegularExpressions.Regex.Match(detail, @"'([^']+)'");
            return match.Success ? match.Groups[1].Value : string.Empty;
        }

        #endregion
    }
}
