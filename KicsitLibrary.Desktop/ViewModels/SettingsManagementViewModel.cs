using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Desktop.Helpers;
using KicsitLibrary.Desktop.Services;

namespace KicsitLibrary.Desktop.ViewModels
{
    /// <summary>One editable setting. A stored credential is never shown, only replaced or removed.</summary>
    public sealed partial class SettingRow(SettingsItemView item) : ObservableObject
    {
        public string Key { get; } = item.Key;
        public string Name { get; } = item.DisplayName;
        public string Description { get; } = item.Description ?? string.Empty;
        public string DefaultValue { get; } = item.DefaultValue;
        public bool IsBoolean { get; } = item.DataType == "Boolean";
        public bool IsSensitive { get; } = item.IsSensitive;
        public bool IsText => !IsBoolean && !IsSensitive;
        public bool HasSavedValue { get; } = item.IsSensitive && item.HasValue;
        public string SecretHint => HasSavedValue ? "Saved. Type a new value to replace it." : "Not set";
        public bool RequiresRestart { get; } = item.RequiresRestart;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsChanged))]
        [NotifyPropertyChangedFor(nameof(IsOn))]
        private string _value = item.Value;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsChanged))]
        private bool _removeSavedValue;

        [ObservableProperty] private string _errorMessage = string.Empty;

        public bool IsOn
        {
            get => bool.TryParse(Value, out var value) && value;
            set => Value = value ? "True" : "False";
        }

        public bool IsChanged => IsSensitive ? Value.Length > 0 || RemoveSavedValue : Value != item.Value;
        public string NewValue => RemoveSavedValue && Value.Length == 0 ? string.Empty : Value.Trim();

        public void Discard()
        {
            Value = item.Value;
            RemoveSavedValue = false;
            ErrorMessage = string.Empty;
        }
    }

    public sealed class SettingSection(string name, string description, IReadOnlyList<SettingRow> rows)
    {
        public string Name { get; } = name;
        public string Description { get; } = description;
        public IReadOnlyList<SettingRow> Rows { get; } = rows;
    }

    /// <summary>The live state of something that a section configures, with an optional action.</summary>
    public sealed record SectionStatus(
        string Name,
        string State,
        bool IsReady,
        string Detail = "",
        string ActionText = "",
        ICommand? Action = null)
    {
        public bool HasAction => Action != null;
    }

    public partial class SettingsManagementViewModel : PageViewModel, INavigationTarget
    {
        private const string Email = "Email SMTP";
        private const string Sms = "SMS and WhatsApp";
        private const string Scheduler = "Scheduler";
        private const string Backups = "Backups";
        private const string TwoFactor = "Two Factor Authentication";
        private const string ExternalLogin = "External Login";
        private const string FinancialYearSection = "Financial Year";
        private const string History = "Change History";

        private static readonly Dictionary<string, string> Descriptions = new()
        {
            ["General"] = "Names, borrowing limits, loan period and fines.",
            [Email] = "The mail server for every email of the system. For Gmail use smtp.gmail.com, port 587 and an app password.",
            ["Notifications"] = "Choose which emails the system sends and how often it repeats them.",
            [Sms] = "Messages through Twilio. An account with the provider is required.",
            [Scheduler] = "Background work while the application is open.",
            [Backups] = "Defaults for manual and automatic backups.",
            ["Security"] = "Sign in protection and database locks.",
            ["Authentication"] = "Who may ask for an account.",
            [TwoFactor] = "An extra code by email at sign in. It works only when email delivery works.",
            [ExternalLogin] = "Microsoft and Google sign in for approved accounts with the same verified email.",
            ["UI Preferences"] = "These preferences apply to this application at once. Only the light theme is available.",
            [FinancialYearSection] = "The year from 1 July to 30 June that reports, audits, fines and inventory use.",
            ["Runtime Paths"] = "Folders and the database file. Changes need a restart.",
            [History] = "The latest changes to the settings. Saved credentials are never listed."
        };

        private readonly ISettingsManagementService _settingsService;
        private readonly IAuthenticationService _authService;
        private readonly IEmailDiagnosticsService _emailDiagnostics;
        private readonly IOverdueSchedulerService _overdueScheduler;
        private readonly IMaintenanceService _maintenanceService;
        private readonly IAutomaticBackupSchedulerService _backupScheduler;
        private readonly IExternalLoginService _externalLogin;
        private readonly INavigationService _navigationService;
        private readonly ISessionService _sessionService;
        private IReadOnlyList<SettingSection> _allSections = [];

        public ObservableCollection<SettingSection> Sections { get; } = [];
        public ObservableCollection<SettingRow> Rows { get; } = [];
        public ObservableCollection<SectionStatus> Statuses { get; } = [];
        public ObservableCollection<SettingsAuditItem> Changes { get; } = [];
        public FinancialYearSelector FinancialYear => FinancialYearSelector.Current;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsEmailSection))]
        [NotifyPropertyChangedFor(nameof(IsFinancialYearSection))]
        [NotifyPropertyChangedFor(nameof(IsHistorySection))]
        private SettingSection? _selectedSection;

        [ObservableProperty] private string _searchText = string.Empty;
        [ObservableProperty] private string _testRecipient = string.Empty;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
        [NotifyCanExecuteChangedFor(nameof(DiscardCommand))]
        private bool _hasChanges;

        public bool IsEmailSection => SelectedSection?.Name == Email;
        public bool IsFinancialYearSection => SelectedSection?.Name == FinancialYearSection;
        public bool IsHistorySection => SelectedSection?.Name == History;

        public SettingsManagementViewModel(
            ISettingsManagementService settingsService,
            IAuthenticationService authService,
            IEmailDiagnosticsService emailDiagnostics,
            IOverdueSchedulerService overdueScheduler,
            IMaintenanceService maintenanceService,
            IAutomaticBackupSchedulerService backupScheduler,
            IExternalLoginService externalLogin,
            INavigationService navigationService,
            ISessionService sessionService)
        {
            _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));
            _emailDiagnostics = emailDiagnostics ?? throw new ArgumentNullException(nameof(emailDiagnostics));
            _overdueScheduler = overdueScheduler ?? throw new ArgumentNullException(nameof(overdueScheduler));
            _maintenanceService = maintenanceService ?? throw new ArgumentNullException(nameof(maintenanceService));
            _backupScheduler = backupScheduler ?? throw new ArgumentNullException(nameof(backupScheduler));
            _externalLogin = externalLogin ?? throw new ArgumentNullException(nameof(externalLogin));
            _navigationService = navigationService ?? throw new ArgumentNullException(nameof(navigationService));
            _sessionService = sessionService ?? throw new ArgumentNullException(nameof(sessionService));
        }

        public Task OnNavigatedToAsync(object? parameter)
        {
            TestRecipient = _authService.CurrentUser?.Email ?? string.Empty;
            return ReloadAsync();
        }

        // ==========================================
        // SECTIONS
        // ==========================================
        private Task ReloadAsync(string message = "") => RunAsync(async () =>
        {
            await LoadAsync();
            StatusMessage = message;
        }, "The settings could not be loaded.");

        private async Task LoadAsync()
        {
            var sections = (await _settingsService.GetSettingsCategoriesAsync())
                .Select(category => new SettingSection(
                    category.Name,
                    Descriptions.GetValueOrDefault(category.Name, string.Empty),
                    category.Settings.Where(item => item.IsEditable).Select(CreateRow).ToList()))
                .ToList();
            sections.Add(new SettingSection(FinancialYearSection, Descriptions[FinancialYearSection], []));
            sections.Add(new SettingSection(History, Descriptions[History], []));
            _allSections = sections;
            Changes.Clear();
            foreach (var change in await _settingsService.GetSettingsAuditAsync())
            {
                Changes.Add(change);
            }

            HasChanges = false;
            ShowSections(SelectedSection?.Name);
            await LoadStatusesAsync();
        }

        private SettingRow CreateRow(SettingsItemView item)
        {
            var row = new SettingRow(item);
            row.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(SettingRow.IsChanged))
                {
                    HasChanges = _allSections.SelectMany(section => section.Rows).Any(candidate => candidate.IsChanged);
                }
            };
            return row;
        }

        partial void OnSearchTextChanged(string value) => ShowSections(SelectedSection?.Name);

        private void ShowSections(string? selectedName)
        {
            var term = SearchText.Trim();
            Sections.Clear();
            foreach (var section in _allSections.Where(section => term.Length == 0 ||
                         Matches(section.Name, term) || section.Rows.Any(row => Matches(row, term))))
            {
                Sections.Add(section);
            }

            SelectedSection = Sections.FirstOrDefault(section => section.Name == selectedName) ?? Sections.FirstOrDefault();
            ShowRows();
        }

        private void ShowRows()
        {
            var term = SearchText.Trim();
            Rows.Clear();
            if (SelectedSection == null)
            {
                return;
            }

            var showAll = term.Length == 0 || Matches(SelectedSection.Name, term);
            foreach (var row in SelectedSection.Rows.Where(row => showAll || Matches(row, term)))
            {
                Rows.Add(row);
            }
        }

        private static bool Matches(string text, string term) => text.Contains(term, StringComparison.OrdinalIgnoreCase);

        private static bool Matches(SettingRow row, string term) =>
            Matches(row.Name, term) || Matches(row.Description, term) || Matches(row.Key, term);

        partial void OnSelectedSectionChanged(SettingSection? value)
        {
            ShowRows();
            Statuses.Clear();
            if (value != null && !IsBusy)
            {
                _ = RunAsync(LoadStatusesAsync, "The status could not be read.");
            }
        }

        // ==========================================
        // SAVE
        // ==========================================
        [RelayCommand(CanExecute = nameof(HasChanges))]
        private Task SaveAsync() => RunAsync(async () =>
        {
            var changed = _allSections.SelectMany(section => section.Rows).Where(row => row.IsChanged).ToList();
            var isValid = true;
            foreach (var row in changed)
            {
                var validation = await _settingsService.ValidateSettingAsync(row.Key, row.NewValue);
                row.ErrorMessage = validation.IsValid ? string.Empty : validation.ErrorMessage ?? "This value is not valid.";
                isValid &= validation.IsValid;
            }

            if (!isValid)
            {
                var problem = changed.First(row => row.ErrorMessage.Length > 0);
                SelectedSection = _allSections.First(section => section.Rows.Contains(problem));
                ErrorMessage = $"Nothing was saved. {problem.Name}: {problem.ErrorMessage}.";
                return;
            }

            var needsRestart = false;
            foreach (var row in changed)
            {
                var result = await _settingsService.UpdateSettingAsync(new SettingsUpdateRequest
                {
                    Key = row.Key,
                    NewValue = row.NewValue,
                    RequestedByUserId = _authService.CurrentUser?.Id,
                    RequestedByUserName = _authService.CurrentUser?.FullName
                });
                if (!result.Succeeded)
                {
                    throw new InvalidOperationException($"{row.Name}: {result.ErrorMessage}");
                }

                needsRestart |= result.RequiresRestart;
            }

            await LoadAsync();
            UiPreferences.Current.Apply(_allSections.SelectMany(section => section.Rows)
                .Where(row => !row.IsSensitive)
                .ToDictionary(row => row.Key, row => row.Value));
            StatusMessage = needsRestart
                ? $"{changed.Count} setting(s) were saved. Restart the application to use the new location."
                : $"{changed.Count} setting(s) were saved.";
        }, "The settings were not saved.");

        [RelayCommand(CanExecute = nameof(HasChanges))]
        private void Discard()
        {
            foreach (var row in _allSections.SelectMany(section => section.Rows))
            {
                row.Discard();
            }

            HasChanges = false;
            StatusMessage = "The changes were discarded.";
            ErrorMessage = string.Empty;
        }

        [RelayCommand]
        private void UseDefault(SettingRow? row)
        {
            if (row != null)
            {
                row.Value = row.DefaultValue;
                row.ErrorMessage = string.Empty;
            }
        }

        [RelayCommand]
        private Task ExportSettingsAsync() => RunAsync(async () =>
        {
            var result = await _settingsService.ExportSettingsSnapshotAsync(_authService.CurrentUser?.Id);
            Report(result.Succeeded, $"The settings without credentials were saved as {result.FilePath}", result.ErrorMessage);
        }, "The settings were not exported.");

        // ==========================================
        // STATUS AND ACTIONS
        // ==========================================
        private async Task LoadStatusesAsync()
        {
            var statuses = SelectedSection?.Name switch
            {
                Email => await GetEmailStatusAsync(),
                Scheduler => await GetSchedulerStatusAsync(),
                Backups => await GetBackupStatusAsync(),
                TwoFactor => await GetTwoFactorStatusAsync(),
                ExternalLogin => await GetExternalLoginStatusAsync(),
                _ => []
            };
            Statuses.Clear();
            foreach (var status in statuses)
            {
                Statuses.Add(status);
            }
        }

        private async Task<IReadOnlyList<SectionStatus>> GetEmailStatusAsync()
        {
            var status = await _emailDiagnostics.GetStatusAsync();
            var lastSuccess = status.LastSuccessfulTestAt == null
                ? "No test email was delivered yet."
                : $"Last successful test: {Format(status.LastSuccessfulTestAt)}.";
            return
            [
                new("SMTP connection",
                    status.State,
                    status.IsReady,
                    status.LastError.Length == 0 ? lastSuccess : $"{lastSuccess} Last problem: {status.LastError}",
                    "Check Settings",
                    ValidateEmailCommand)
            ];
        }

        private async Task<IReadOnlyList<SectionStatus>> GetSchedulerStatusAsync()
        {
            var overdue = await _overdueScheduler.GetStatusAsync();
            var lastRun = overdue.LastRunAt?.ToLocalTime();
            var statuses = new List<SectionStatus>
            {
                Describe(
                    "Overdue scheduler",
                    overdue.Enabled,
                    lastRun,
                    lastRun?.AddMinutes(overdue.IntervalMinutes),
                    overdue.LastMessage,
                    RunOverdueNowCommand)
            };
            foreach (var job in await _maintenanceService.GetStatusAsync())
            {
                statuses.Add(Describe(
                    job.Name,
                    job.IsEnabled,
                    job.LastRunAt,
                    job.NextRunAt,
                    job.LastMessage,
                    job.Job == MaintenanceJob.ReservationQueue ? RunReservationsNowCommand : RunFineRemindersNowCommand));
            }

            return statuses;
        }

        private static SectionStatus Describe(
            string name, bool isEnabled, DateTime? lastRun, DateTime? nextRun, string message, ICommand action) =>
            new(name,
                isEnabled ? $"On. Next run: {Format(nextRun) ?? "soon"}" : "Turned off",
                isEnabled,
                lastRun == null ? "It has not run yet." : $"Last run: {Format(lastRun)}. {message}",
                "Run Now",
                action);

        private async Task<IReadOnlyList<SectionStatus>> GetBackupStatusAsync()
        {
            var status = await _backupScheduler.GetSchedulerStatusAsync();
            var lastRun = status.LastRunAt?.ToLocalTime();
            return
            [
                Describe(
                    "Automatic backup",
                    status.Enabled,
                    lastRun,
                    lastRun?.AddHours(status.IntervalHours),
                    status.LastMessage,
                    RunBackupNowCommand),
                new("Backup page", "Create, verify and clean up backups", true, string.Empty, "Open Backup", OpenBackupCommand)
            ];
        }

        private async Task<IReadOnlyList<SectionStatus>> GetTwoFactorStatusAsync()
        {
            var email = await _emailDiagnostics.GetStatusAsync();
            return
            [
                new("Code delivery", email.IsReady ? "Email delivery is ready." : email.State, email.IsReady),
                new("Your account",
                    _authService.CurrentUser?.IsTwoFactorEnabled == true ? "A code is asked at sign in." : "Not turned on for your account.",
                    _authService.CurrentUser?.IsTwoFactorEnabled == true,
                    string.Empty,
                    "Account Security",
                    OpenAccountSecurityCommand)
            ];
        }

        private async Task<IReadOnlyList<SectionStatus>> GetExternalLoginStatusAsync()
        {
            var statuses = new List<SectionStatus>();
            foreach (var provider in new[] { ExternalProviders.Microsoft, ExternalProviders.Google })
            {
                var status = await _externalLogin.GetStatusAsync(provider);
                statuses.Add(new SectionStatus($"{provider} sign in", status.Message, status.IsConfigured));
            }

            return statuses;
        }

        private static string? Format(DateTime? value) => value?.ToString("dd-MMM-yyyy hh:mm tt");

        private bool WarnAboutChanges()
        {
            if (!HasChanges)
            {
                return false;
            }

            Report(false, "Save or discard your changes first. This action uses the saved settings.");
            return true;
        }

        private Task RunNowAsync(Func<Task<(bool Succeeded, string Message)>> action) => WarnAboutChanges()
            ? Task.CompletedTask
            : RunAsync(async () =>
            {
                var (succeeded, message) = await action();
                await LoadStatusesAsync();
                Report(succeeded, message);
            }, "The action failed.");

        [RelayCommand]
        private Task ValidateEmailAsync() => RunNowAsync(async () =>
        {
            var result = await _emailDiagnostics.ValidateConfigurationAsync();
            return (result.IsValid, result.Message);
        });

        [RelayCommand]
        private Task SendTestEmailAsync() => RunNowAsync(async () =>
        {
            var result = await _emailDiagnostics.SendTestEmailAsync(TestRecipient);
            return (result.Succeeded, result.Message);
        });

        [RelayCommand]
        private Task RunOverdueNowAsync() => RunNowAsync(async () =>
        {
            var result = await _overdueScheduler.RunManualOverdueCheckAsync(_authService.CurrentUser?.Id);
            return (result.Succeeded, result.FailureReason ?? result.Message);
        });

        [RelayCommand]
        private Task RunReservationsNowAsync() =>
            RunNowAsync(async () => (true, await _maintenanceService.RunAsync(MaintenanceJob.ReservationQueue)));

        [RelayCommand]
        private Task RunFineRemindersNowAsync() =>
            RunNowAsync(async () => (true, await _maintenanceService.RunAsync(MaintenanceJob.FineReminders)));

        [RelayCommand]
        private Task RunBackupNowAsync() => RunNowAsync(async () =>
        {
            var result = await _backupScheduler.RunBackupNowAsync();
            return (result.Succeeded, result.Succeeded ? $"{result.Message} {result.BackupFilePath}" : result.ErrorMessage ?? result.Message);
        });

        [RelayCommand]
        private void OpenBackup()
        {
            if (!WarnAboutChanges())
            {
                _navigationService.NavigateTo(ViewNames.Backup);
            }
        }

        [RelayCommand]
        private void OpenAccountSecurity() => _sessionService.ShowAccountSecurity();
    }
}
