using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KicsitLibrary.Core.Interfaces;
using KicsitLibrary.Core.Models;
using KicsitLibrary.Desktop.Helpers;
using KicsitLibrary.Desktop.Services;
using Microsoft.Win32;

namespace KicsitLibrary.Desktop.ViewModels
{
    public partial class RestoreManagementViewModel : PageViewModel, INavigationTarget
    {
        private readonly IRestoreService _restoreService;
        private readonly IRestoreDialogService _dialogService;
        private readonly IUserPromptService _promptService;

        public PagedList<RestoreHistoryItem> History { get; } = new();
        public IReadOnlyList<string> StatusOptions { get; } =
            [MemberOptions.Any, "Started", "PendingRestart", "Completed", "Failed", "RolledBack", "CriticalFailure"];

        [ObservableProperty] private RestoreStatusSummary _summary = new();
        [ObservableProperty] private string _searchText = string.Empty;
        [ObservableProperty] private string _selectedStatus = MemberOptions.Any;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(PreviewBackupCommand))]
        private string _backupFilePath = string.Empty;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(ViewDetailsCommand))]
        private RestoreHistoryItem? _selectedRestore;

        public RestoreManagementViewModel(
            IRestoreService restoreService,
            IRestoreDialogService dialogService,
            IUserPromptService promptService)
        {
            _restoreService = restoreService ?? throw new ArgumentNullException(nameof(restoreService));
            _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
            _promptService = promptService ?? throw new ArgumentNullException(nameof(promptService));
        }

        public Task OnNavigatedToAsync(object? parameter) => RefreshAsync();

        [RelayCommand]
        public Task RefreshAsync() => RunAsync(async () =>
        {
            History.Load(await _restoreService.GetRestoreHistoryAsync(new RestoreHistoryFilter
            {
                SearchText = SearchText,
                Status = MemberOptions.Selected(SelectedStatus)
            }));
            Summary = await _restoreService.GetRestoreStatusSummaryAsync();
        }, "The restore history could not be loaded.");

        [RelayCommand]
        private void ChooseBackup()
        {
            var dialog = new OpenFileDialog
            {
                Title = "Choose a backup",
                Filter = "Library backups (*.db)|*.db|All files (*.*)|*.*",
                CheckFileExists = true
            };
            if (dialog.ShowDialog() == true)
            {
                BackupFilePath = dialog.FileName;
            }
        }

        private bool HasPath() => !string.IsNullOrWhiteSpace(BackupFilePath);
        private bool HasSelection() => SelectedRestore != null;

        [RelayCommand(CanExecute = nameof(HasPath))]
        private async Task PreviewBackupAsync()
        {
            await _dialogService.ShowRestorePreviewAsync(BackupFilePath.Trim());
            await RefreshAsync();
        }

        [RelayCommand(CanExecute = nameof(HasSelection))]
        private void ViewDetails()
        {
            var item = SelectedRestore!;
            _promptService.ShowSlip("Restore Details", new List<SlipLine>
            {
                new("Status", Labels.Split(item.Status)),
                new("Started", item.CreatedAt.ToLocalTime().ToString("dd-MMM-yyyy hh:mm tt")),
                new("Finished", item.FinishedAt?.ToLocalTime().ToString("dd-MMM-yyyy hh:mm tt") ?? string.Empty),
                new("Requested by", item.RequestedByUserName),
                new("Reason", item.Reason),
                new("Backup file", item.BackupFilePath),
                new("Safety backup", item.SafetyBackupFilePath),
                new("Restored database", item.RestoredDatabasePath),
                new("Checksum (SHA 256)", item.ChecksumSha256),
                new("Rolled back", item.RolledBack ? "Yes" : "No"),
                new("Problem", item.ErrorMessage)
            }.Where(line => !string.IsNullOrWhiteSpace(line.Value)).ToList());
        }
    }
}
