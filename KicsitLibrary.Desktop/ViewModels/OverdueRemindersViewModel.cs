using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Desktop.Helpers;
using KicsitLibrary.Desktop.Services;

namespace KicsitLibrary.Desktop.ViewModels
{
    public partial class OverdueRemindersViewModel : PageViewModel, INavigationTarget
    {
        private const string LoadFailure = "The overdue list could not be loaded.";
        private const string NotSent = "Not sent";

        private readonly IOverdueService _overdueService;
        private readonly IOverdueSchedulerService _schedulerService;
        private readonly INotificationService _notificationService;
        private readonly IEmailDiagnosticsService _emailDiagnostics;
        private readonly IAuthenticationService _authenticationService;
        private readonly IRecordDetailsService _recordDetailsService;
        private readonly INavigationService _navigationService;
        private IReadOnlyList<OverdueItem> _allItems = [];

        public PagedList<OverdueItem> OverdueItems { get; } = new();
        public IReadOnlyList<string> CategoryOptions { get; } = [MemberOptions.Any, .. MemberCategory.All.Select(item => item.Name)];
        public IReadOnlyList<string> ReminderOptions { get; } = [MemberOptions.Any, NotSent, "Pending", "Failed", "Sent"];
        public ObservableCollection<string> Departments { get; } = [MemberOptions.Any];

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(SendSelectedCommand))]
        [NotifyCanExecuteChangedFor(nameof(OpenProfileCommand))]
        [NotifyCanExecuteChangedFor(nameof(OpenMaterialCommand))]
        private OverdueItem? _selectedItem;

        [ObservableProperty] private string _searchText = string.Empty;
        [ObservableProperty] private string _selectedCategory = MemberOptions.Any;
        [ObservableProperty] private string _selectedDepartment = MemberOptions.Any;
        [ObservableProperty] private string _selectedReminder = MemberOptions.Any;
        [ObservableProperty] private string _minimumDays = string.Empty;
        [ObservableProperty] private string _minimumFine = string.Empty;
        [ObservableProperty] private DateTime? _dueFrom;
        [ObservableProperty] private DateTime? _dueTo;
        [ObservableProperty] private bool _showReturned;
        [ObservableProperty] private string _filterMessage = string.Empty;

        [ObservableProperty] private string _schedulerState = string.Empty;
        [ObservableProperty] private bool _isSchedulerEnabled;
        [ObservableProperty] private string _lastRun = "Never";
        [ObservableProperty] private string _nextRun = "Not scheduled";
        [ObservableProperty] private string _lastResult = "The scheduler has not run yet.";
        [ObservableProperty] private string _emailState = string.Empty;
        [ObservableProperty] private bool _isEmailReady;
        [ObservableProperty] private int _pendingEmails;
        [ObservableProperty] private int _failedEmails;
        [ObservableProperty] private string _totalFine = string.Empty;

        public OverdueRemindersViewModel(
            IOverdueService overdueService,
            IOverdueSchedulerService schedulerService,
            INotificationService notificationService,
            IEmailDiagnosticsService emailDiagnostics,
            IAuthenticationService authenticationService,
            IRecordDetailsService recordDetailsService,
            INavigationService navigationService)
        {
            _overdueService = overdueService ?? throw new ArgumentNullException(nameof(overdueService));
            _schedulerService = schedulerService ?? throw new ArgumentNullException(nameof(schedulerService));
            _notificationService = notificationService ?? throw new ArgumentNullException(nameof(notificationService));
            _emailDiagnostics = emailDiagnostics ?? throw new ArgumentNullException(nameof(emailDiagnostics));
            _authenticationService = authenticationService ?? throw new ArgumentNullException(nameof(authenticationService));
            _recordDetailsService = recordDetailsService ?? throw new ArgumentNullException(nameof(recordDetailsService));
            _navigationService = navigationService ?? throw new ArgumentNullException(nameof(navigationService));
        }

        public Task OnNavigatedToAsync(object? parameter) => RefreshAsync();

        partial void OnSearchTextChanged(string value) => ApplyFilters();
        partial void OnSelectedCategoryChanged(string value) => ApplyFilters();
        partial void OnSelectedDepartmentChanged(string value) => ApplyFilters();
        partial void OnSelectedReminderChanged(string value) => ApplyFilters();
        partial void OnMinimumDaysChanged(string value) => ApplyFilters();
        partial void OnMinimumFineChanged(string value) => ApplyFilters();
        partial void OnDueFromChanged(DateTime? value) => ApplyFilters();
        partial void OnDueToChanged(DateTime? value) => ApplyFilters();
        partial void OnShowReturnedChanged(bool value) => _ = RefreshAsync();

        // ==========================================
        // SCHEDULER
        // ==========================================
        [RelayCommand]
        private Task RunSchedulerNowAsync() => RunAsync(async () =>
        {
            var result = await _schedulerService.RunManualOverdueCheckAsync(CurrentUserId);
            await LoadAsync();
            if (result.Succeeded)
            {
                StatusMessage = result.Message;
            }
            else
            {
                ErrorMessage = result.FailureReason ?? result.Message;
            }
        }, "The scheduler run failed.");

        [RelayCommand]
        private Task RefreshSchedulerStatusAsync() => RunAsync(async () =>
        {
            await LoadStatusAsync();
            StatusMessage = "The scheduler status is up to date.";
        }, "The scheduler status could not be read.");

        private async Task LoadStatusAsync()
        {
            var status = await _schedulerService.GetStatusAsync();
            IsSchedulerEnabled = status.Enabled;
            SchedulerState = status.IsRunning ? "Running" : status.Enabled ? "Active" : "Turned off";
            LastRun = Format(status.LastRunAt?.ToLocalTime()) ?? "Never";
            NextRun = !status.Enabled
                ? "Turned off in Settings"
                : Format(status.LastRunAt?.ToLocalTime().AddMinutes(status.IntervalMinutes)) ?? "Within one interval";
            LastResult = string.IsNullOrWhiteSpace(status.LastMessage) ? "The scheduler has not run yet." : status.LastMessage;

            var emails = (await _notificationService.GetNotificationsAsync()).Where(item => item.Channel == "Email").ToList();
            PendingEmails = emails.Count(item => item.Status == NotificationStatus.Pending);
            FailedEmails = emails.Count(item => item.Status == NotificationStatus.Failed);
            var email = await _emailDiagnostics.GetStatusAsync();
            IsEmailReady = email.IsReady;
            EmailState = email.State;
        }

        private static string? Format(DateTime? value) => value?.ToString("dd-MMM-yyyy hh:mm tt");

        // ==========================================
        // EMAIL
        // ==========================================
        private bool HasSelection() => SelectedItem != null;

        [RelayCommand(CanExecute = nameof(HasSelection))]
        private Task SendSelectedAsync() => RunAsync(async () =>
        {
            var item = SelectedItem!;
            var created = await _overdueService.CreateReminderForIssueAsync(item.IssueRecordId, CurrentUserId);
            var email = (await _notificationService.GetNotificationsAsync()).FirstOrDefault(record =>
                record.IssueRecordId == item.IssueRecordId &&
                record.NotificationType == NotificationType.OverdueReminder &&
                record.Channel == "Email");
            if (email == null || email.Status == NotificationStatus.Sent)
            {
                await LoadAsync();
                ErrorMessage = email == null
                    ? created.Message
                    : $"{item.MemberName} already received a reminder on {email.SentAt?.ToLocalTime():dd-MMM-yyyy}. {item.ReasonIfCannotSend}";
                return;
            }

            var delivery = await _notificationService.RetryNotificationRecordAsync(email.Id, CurrentUserId);
            await LoadAsync();
            if (delivery.Succeeded)
            {
                StatusMessage = $"The mail server accepted the reminder for {item.MemberName}.";
            }
            else
            {
                ErrorMessage = $"The reminder for {item.MemberName} was not sent. {delivery.Message}";
            }
        }, "The reminder was not sent.");

        [RelayCommand]
        private Task SendAllPendingAsync() =>
            RunBatchAsync(() => _notificationService.SendPendingEmailNotificationsAsync(CurrentUserId));

        [RelayCommand]
        private Task RetryFailedAsync() =>
            RunBatchAsync(() => _notificationService.RetryFailedEmailNotificationsAsync(CurrentUserId));

        private Task RunBatchAsync(Func<Task<NotificationBatchDeliveryResult>> send) => RunAsync(async () =>
        {
            var result = await send();
            await LoadAsync();
            if (result.FailedCount > 0)
            {
                ErrorMessage = result.Message;
            }
            else
            {
                StatusMessage = result.Message;
            }
        }, "The emails were not sent.");

        [RelayCommand]
        private Task ValidateEmailSettingsAsync() => RunAsync(async () =>
        {
            var result = await _emailDiagnostics.ValidateConfigurationAsync();
            if (result.IsValid)
            {
                StatusMessage = "The email settings are complete. Use Send Test Email in Settings to prove delivery.";
            }
            else
            {
                ErrorMessage = result.Message;
            }
        }, "The email settings could not be checked.");

        [RelayCommand]
        private void OpenNotificationCenter() => _navigationService.NavigateTo(ViewNames.Notifications);

        // ==========================================
        // LIST
        // ==========================================
        [RelayCommand]
        public Task RefreshAsync() => RunAsync(LoadAsync, LoadFailure);

        private async Task LoadAsync()
        {
            var selectedId = SelectedItem?.IssueRecordId;

            // Late returns pile up over the years, so they are read only when someone asks for them.
            var includeReturned = ShowReturned;
            _allItems = await Task.Run(() => includeReturned
                ? _overdueService.GetOverdueItemsAsync()
                : _overdueService.GetOpenOverdueItemsAsync());
            var department = SelectedDepartment;
            Departments.Clear();
            foreach (var name in _allItems.Select(item => item.Department).Where(name => name.Length > 0).Distinct().Order().Prepend(MemberOptions.Any))
            {
                Departments.Add(name);
            }

            SelectedDepartment = Departments.Contains(department) ? department : MemberOptions.Any;
            ApplyFilters();
            SelectedItem = OverdueItems.Items.FirstOrDefault(item => item.IssueRecordId == selectedId);
            await LoadStatusAsync();
        }

        private void ApplyFilters()
        {
            if (!TryRead(MinimumDays, out var days) || !TryRead(MinimumFine, out var fine))
            {
                FilterMessage = "Enter numbers only.";
                return;
            }

            FilterMessage = string.Empty;
            var term = SearchText.Trim();
            var items = _allItems.Where(item =>
                (ShowReturned || !item.IsReturned) &&
                (SelectedCategory == MemberOptions.Any || MemberCategory.For(item.MemberType).Name == SelectedCategory) &&
                (SelectedDepartment is null or MemberOptions.Any || item.Department == SelectedDepartment) &&
                (SelectedReminder == MemberOptions.Any || item.ReminderText == SelectedReminder) &&
                item.DaysOverdue >= days &&
                item.CurrentFineAmount >= fine &&
                (DueFrom == null || item.ExpectedReturnDate.ToLocalTime().Date >= DueFrom.Value.Date) &&
                (DueTo == null || item.ExpectedReturnDate.ToLocalTime().Date <= DueTo.Value.Date) &&
                (term.Length == 0 ||
                 new[] { item.IssueNumber, item.AccessionNumber, item.BookTitle, item.MemberName, item.MemberCode, item.MemberEmail }
                     .Any(text => text.Contains(term, StringComparison.OrdinalIgnoreCase)))).ToList();
            OverdueItems.Load(items);
            TotalFine = $"Rs. {items.Sum(item => item.CurrentFineAmount):N0}";
        }

        private static bool TryRead(string text, out decimal value)
        {
            value = 0;
            return string.IsNullOrWhiteSpace(text) ||
                   (decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out value) && value >= 0);
        }

        [RelayCommand]
        private void ClearFilters()
        {
            SearchText = MinimumDays = MinimumFine = string.Empty;
            SelectedCategory = SelectedDepartment = SelectedReminder = MemberOptions.Any;
            DueFrom = DueTo = null;
            ShowReturned = false;
        }

        [RelayCommand(CanExecute = nameof(HasSelection))]
        private void OpenProfile() =>
            _recordDetailsService.OpenMemberProfile(SelectedItem!.MemberId, SelectedItem.MemberType);

        [RelayCommand(CanExecute = nameof(HasSelection))]
        private Task OpenMaterialAsync() => _recordDetailsService.OpenBookDetailsAsync(SelectedItem!.BookMasterId);

        private int? CurrentUserId => _authenticationService.CurrentUser?.Id;
    }
}
