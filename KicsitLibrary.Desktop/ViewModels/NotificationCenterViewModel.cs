using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Entities;
using KicsitLibrary.Core.Enums;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Desktop.Helpers;
using KicsitLibrary.Desktop.Services;

namespace KicsitLibrary.Desktop.ViewModels
{
    public sealed class NotificationRow(NotificationRecord record)
    {
        public NotificationRecord Record { get; } = record;
        public DateTime CreatedOn { get; } = record.CreatedAt.ToLocalTime();
        public string TypeName { get; } = Labels.Split(record.NotificationType.ToString());
        public string StateName { get; } = Labels.Split(record.DeliveryState.ToString());
        public string Channel { get; } = record.Channel == "InApp" ? "In app" : record.Channel;
        public string Recipient { get; } = record.RecipientName;
        public string RecipientNumber { get; } = record.RecipientCode;
        public string Email { get; } = record.RecipientEmail ?? "Missing";
        public string Subject { get; } = record.Subject;
        public string Message { get; } = record.Message;
        public int Attempts { get; } = record.RetryCount;
        public DateTime? LastAttempt { get; } = record.LastAttemptAt?.ToLocalTime();
        public DateTime? SentOn { get; } = record.SentAt?.ToLocalTime();
        public DateTime? ReadOn { get; } = record.ReadAt?.ToLocalTime();
        public string Problem { get; } = record.Status == NotificationStatus.Sent ? string.Empty : record.FailureReason ?? string.Empty;
        public bool CanSend => Record.Channel != "InApp" && Record.Status != NotificationStatus.Sent && !Record.ContainsWithheldContent;
    }

    /// <summary>Counts and tabs of the Notification Center.</summary>
    public sealed partial class NotificationTab(string name, Func<NotificationRecord, bool> matches) : ObservableObject
    {
        public string Name { get; } = name;
        public Func<NotificationRecord, bool> Matches { get; } = matches;

        [ObservableProperty] private int _count;
    }

    public partial class NotificationCenterViewModel : PageViewModel, INavigationTarget
    {
        private readonly INotificationService _notificationService;
        private readonly IEmailDiagnosticsService _emailDiagnostics;
        private readonly IAuthenticationService _authenticationService;
        private IReadOnlyList<NotificationRecord> _all = [];

        public PagedList<NotificationRow> Notifications { get; } = new();
        public IReadOnlyList<NotificationTab> Tabs { get; } =
        [
            new("Pending", item => item.DeliveryState is NotificationDeliveryState.Pending or NotificationDeliveryState.Queued),
            new("Sent", item => item.DeliveryState == NotificationDeliveryState.Sent),
            new("Failed", item => item.DeliveryState is NotificationDeliveryState.Failed or NotificationDeliveryState.RetryPending or NotificationDeliveryState.SmtpNotConfigured),
            new("Missing email", item => item.DeliveryState == NotificationDeliveryState.MissingEmail),
            new("All", _ => true)
        ];
        public IReadOnlyList<string> ChannelOptions { get; } = [MemberOptions.Any, "In app", "Email", "SMS", "WhatsApp"];
        public IReadOnlyList<string> TypeOptions { get; } =
            [MemberOptions.Any, .. Enum.GetNames<NotificationType>().Select(Labels.Split)];

        [ObservableProperty] private NotificationTab _selectedTab;
        [ObservableProperty] private string _searchText = string.Empty;
        [ObservableProperty] private string _selectedChannel = MemberOptions.Any;
        [ObservableProperty] private string _selectedType = MemberOptions.Any;
        [ObservableProperty] private DateTime? _fromDate;
        [ObservableProperty] private DateTime? _toDate;
        [ObservableProperty] private string _emailState = string.Empty;
        [ObservableProperty] private bool _isEmailReady;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasSelection))]
        [NotifyCanExecuteChangedFor(nameof(SendSelectedCommand))]
        [NotifyCanExecuteChangedFor(nameof(MarkAsReadCommand))]
        private NotificationRow? _selectedNotification;

        public bool HasSelection => SelectedNotification != null;

        public NotificationCenterViewModel(
            INotificationService notificationService,
            IEmailDiagnosticsService emailDiagnostics,
            IAuthenticationService authenticationService)
        {
            _notificationService = notificationService ?? throw new ArgumentNullException(nameof(notificationService));
            _emailDiagnostics = emailDiagnostics ?? throw new ArgumentNullException(nameof(emailDiagnostics));
            _authenticationService = authenticationService ?? throw new ArgumentNullException(nameof(authenticationService));
            _selectedTab = Tabs[0];
        }

        public Task OnNavigatedToAsync(object? parameter) => RefreshAsync();

        partial void OnSelectedTabChanged(NotificationTab value) => ApplyFilters();
        partial void OnSearchTextChanged(string value) => ApplyFilters();
        partial void OnSelectedChannelChanged(string value) => ApplyFilters();
        partial void OnSelectedTypeChanged(string value) => ApplyFilters();
        partial void OnFromDateChanged(DateTime? value) => ApplyFilters();
        partial void OnToDateChanged(DateTime? value) => ApplyFilters();

        [RelayCommand]
        public Task RefreshAsync() => RunAsync(LoadAsync, "The notifications could not be loaded.");

        private async Task LoadAsync()
        {
            _all = await _notificationService.GetNotificationsAsync();
            foreach (var tab in Tabs)
            {
                tab.Count = _all.Count(tab.Matches);
            }

            ApplyFilters();
            var email = await _emailDiagnostics.GetStatusAsync();
            EmailState = email.State;
            IsEmailReady = email.IsReady;
        }

        private void ApplyFilters()
        {
            if (SelectedTab is null)
            {
                return;
            }

            var selectedId = SelectedNotification?.Record.Id;
            var term = SearchText.Trim();
            Notifications.Load(_all
                .Where(SelectedTab.Matches)
                .Select(item => new NotificationRow(item))
                .Where(item =>
                    (SelectedChannel == MemberOptions.Any || item.Channel == SelectedChannel) &&
                    (SelectedType == MemberOptions.Any || item.TypeName == SelectedType) &&
                    (FromDate == null || item.CreatedOn.Date >= FromDate.Value.Date) &&
                    (ToDate == null || item.CreatedOn.Date <= ToDate.Value.Date) &&
                    (term.Length == 0 ||
                     new[] { item.Recipient, item.RecipientNumber, item.Email, item.Subject }
                         .Any(text => text.Contains(term, StringComparison.OrdinalIgnoreCase)))));
            SelectedNotification = Notifications.Items.FirstOrDefault(item => item.Record.Id == selectedId);
        }

        [RelayCommand]
        private void ClearFilters()
        {
            SearchText = string.Empty;
            SelectedChannel = SelectedType = MemberOptions.Any;
            FromDate = ToDate = null;
        }

        private bool CanSendSelected() => SelectedNotification?.CanSend == true;

        [RelayCommand(CanExecute = nameof(CanSendSelected))]
        private Task SendSelectedAsync() => RunAsync(async () =>
        {
            var result = await _notificationService.RetryNotificationRecordAsync(SelectedNotification!.Record.Id, CurrentUserId);
            await LoadAsync();
            Report(result.Succeeded, "The message was accepted for delivery.", $"The message was not sent. {result.Message}");
        }, "The message was not sent.");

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
            Report(result.FailedCount == 0, result.Message);
        }, "The emails were not sent.");

        [RelayCommand]
        private Task ValidateEmailSettingsAsync() => RunAsync(async () =>
        {
            var result = await _emailDiagnostics.ValidateConfigurationAsync();
            Report(result.IsValid, result.Message);
        }, "The email settings could not be checked.");

        private bool CanMarkAsRead() => SelectedNotification is { ReadOn: null };

        [RelayCommand(CanExecute = nameof(CanMarkAsRead))]
        private Task MarkAsReadAsync() => RunAsync(async () =>
        {
            await _notificationService.MarkAsReadAsync(SelectedNotification!.Record.Id, CurrentUserId);
            await LoadAsync();
            StatusMessage = "The notification was marked as read.";
        }, "The notification was not changed.");

        private int? CurrentUserId => _authenticationService.CurrentUser?.Id;
    }
}
