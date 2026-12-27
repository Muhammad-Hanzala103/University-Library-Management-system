using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Desktop.Helpers;
using KicsitLibrary.Desktop.Services;

namespace KicsitLibrary.Desktop.ViewModels
{
    public partial class ActivityLogsViewModel : PageViewModel, INavigationTarget
    {
        private const string LoadFailure = "The activity log could not be loaded.";

        private readonly IActivityLogBrowserService _service;
        private readonly IUserPromptService _promptService;
        private bool _isReady;

        public PagedList<ActivityLogListItem> Logs { get; } = new();
        public ObservableCollection<string> Actions { get; } = [MemberOptions.Any];
        public ObservableCollection<ActivityLogUserOption> Users { get; } = [];

        [ObservableProperty] private ActivityLogSummary _summary = new();
        [ObservableProperty] private string _searchText = string.Empty;
        [ObservableProperty] private string? _selectedAction = MemberOptions.Any;
        [ObservableProperty] private ActivityLogUserOption? _selectedUser;
        [ObservableProperty] private DateTime? _fromDate;
        [ObservableProperty] private DateTime? _toDate;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(OpenDetailsCommand))]
        private ActivityLogListItem? _selectedLog;

        public ActivityLogsViewModel(IActivityLogBrowserService service, IUserPromptService promptService)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
            _promptService = promptService ?? throw new ArgumentNullException(nameof(promptService));
        }

        public async Task OnNavigatedToAsync(object? parameter)
        {
            await RunAsync(async () =>
            {
                foreach (var action in await _service.GetDistinctActionsAsync())
                {
                    Actions.Add(action);
                }

                foreach (var user in await _service.GetDistinctUsersAsync())
                {
                    Users.Add(user);
                }

                await LoadAsync();
            }, LoadFailure);
            _isReady = true;
        }

        partial void OnSearchTextChanged(string value) => FilterChanged();
        partial void OnSelectedActionChanged(string? value) => FilterChanged();
        partial void OnSelectedUserChanged(ActivityLogUserOption? value) => FilterChanged();
        partial void OnFromDateChanged(DateTime? value) => FilterChanged();
        partial void OnToDateChanged(DateTime? value) => FilterChanged();

        private void FilterChanged()
        {
            if (_isReady)
            {
                _ = RunDelayedAsync(LoadAsync, LoadFailure);
            }
        }

        [RelayCommand]
        public Task RefreshAsync() => RunAsync(LoadAsync, LoadFailure);

        private async Task LoadAsync()
        {
            Logs.Load(await _service.GetActivityLogsAsync(BuildFilter()));
            Summary = await _service.GetActivityLogSummaryAsync();
        }

        private ActivityLogFilter BuildFilter() => new()
        {
            SearchText = SearchText,
            Action = MemberOptions.Selected(SelectedAction),
            UserId = SelectedUser?.UserId,
            FromDate = FromDate,
            ToDate = ToDate,
            Limit = 2000
        };

        [RelayCommand]
        private Task ClearFiltersAsync()
        {
            _isReady = false;
            SearchText = string.Empty;
            SelectedAction = MemberOptions.Any;
            SelectedUser = null;
            FromDate = ToDate = null;
            _isReady = true;
            return RefreshAsync();
        }

        private bool HasSelection() => SelectedLog != null;

        [RelayCommand(CanExecute = nameof(HasSelection))]
        private async Task OpenDetailsAsync()
        {
            ActivityLogDetails? log = null;
            await RunAsync(
                async () => log = await _service.GetActivityLogDetailsAsync(SelectedLog!.ActivityLogId),
                "The log entry could not be opened.");
            if (log != null)
            {
                _promptService.ShowSlip("Activity", new List<SlipLine>
                {
                    new("Log number", log.ActivityLogId.ToString()),
                    new("Date and time", log.CreatedAt.ToString("dd-MMM-yyyy hh:mm:ss tt")),
                    new("User", log.UserName),
                    new("User name", log.Username),
                    new("Action", log.Action),
                    new("Outcome", log.Outcome),
                    new("Record type", log.EntityName),
                    new("Record number", log.EntityId?.ToString() ?? string.Empty),
                    new("Details", log.FullDetail)
                }.Where(line => !string.IsNullOrWhiteSpace(line.Value)).ToList());
            }
        }

        [RelayCommand]
        private Task ExportAsync(string format) => RunAsync(async () =>
        {
            var result = await _service.ExportActivityLogSnapshotAsync(BuildFilter(), format);
            Report(result.Succeeded, result.Message, result.ErrorMessage);
        }, "The activity log was not exported.");
    }
}
